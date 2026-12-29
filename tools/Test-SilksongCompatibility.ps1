param(
    [Parameter(Mandatory)][string]$GameRoot,
    [string]$Mod = "$PSScriptRoot/../bin/Release/netstandard2.1/SSMP.dll"
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameRoot 'Hollow Knight Silksong_Data/Managed'
$core = Join-Path $GameRoot 'BepInEx/core'
Add-Type -LiteralPath (Join-Path $core 'Mono.Cecil.dll')
Add-Type -LiteralPath (Join-Path $core 'Mono.Cecil.Rocks.dll')

function Test-ArrayMethod($member) {
    $array = $member.DeclaringType
    if ($member -isnot [Mono.Cecil.MethodReference] -or $array.Rank -ne 2 -or
        !$member.HasThis -or $member.ExplicitThis -or $member.HasGenericParameters -or
        $member.CallingConvention -ne 'Default') { return $false }

    $element = $array.ElementType
    if ($element -is [Mono.Cecil.TypeSpecification]) { return $false }
    $definition = $element.Resolve()
    if (!$definition -or $definition.HasGenericParameters -or
        $definition.IsValueType -ne $element.IsValueType) { return $false }

    $parameters = $member.Parameters
    if ($parameters.Count -lt 2 -or $parameters[0].ParameterType.MetadataType -ne 'Int32' -or
        $parameters[1].ParameterType.MetadataType -ne 'Int32') { return $false }

    $returnsVoid = $member.ReturnType.MetadataType -eq 'Void'
    switch -CaseSensitive ($member.Name) {
        '.ctor' { return $parameters.Count -eq 2 -and $returnsVoid }
        'Get'   { return $parameters.Count -eq 2 -and $member.ReturnType -eq $element }
        'Set'   { return $parameters.Count -eq 3 -and $parameters[2].ParameterType -eq $element -and $returnsVoid }
        default { return $false }
    }
}

function Assert-AnimationHooks($plugin) {
    $manager = $plugin.GetType('SSMP.Animation.AnimationManager')
    $register = $manager.Methods.Where({$_.Name -ceq 'RegisterHooks'})[0].Body.Instructions
    $unregister = $manager.Methods.Where({$_.Name -ceq 'DeregisterHooks'})[0].Body.Instructions
    foreach ($eventName in 'SpriteAnimatorWarpClipToLocalTime', 'SpriteAnimatorProcessEvents') {
        $add = $register.Where({$_.Operand.Name -ceq "add_$eventName"})
        $remove = $unregister.Where({$_.Operand.Name -ceq "remove_$eventName"})
        if ($add.Count -ne 1 -or $remove.Count -ne 1 -or
            $add[0].Previous.Previous.OpCode.Code -ne 'Ldftn' -or
            $add[0].Previous.Previous.Operand -ne $remove[0].Previous.Previous.Operand) {
            throw "Unbalanced animation hook $eventName (add=$($add.Count), remove=$($remove.Count))"
        }
    }
}

function Assert-TinkHook($game, $patcher) {
    $methods = $game.GetType('TinkEffect').Methods.Where({
        $_.HasThis -and $_.FullName -ceq 'System.Boolean TinkEffect::TryDoTinkReactionNoDamager(UnityEngine.GameObject,System.Boolean,System.Boolean,System.Boolean,UnityEngine.Vector2&)'
    })
    if ($methods.Count -ne 1) { throw 'Tink reaction signature changed' }
    $body = $methods[0].Body
    [Mono.Cecil.Rocks.MethodBodyRocks]::SimplifyMacros($body)
    $il = $body.Instructions
    $position = $il.Where({
        $_.OpCode.Code -eq 'Callvirt' -and $_.Operand.FullName -ceq 'UnityEngine.Vector3 UnityEngine.Transform::get_position()' -and
        $_.Previous.OpCode.Code -eq 'Callvirt' -and $_.Previous.Operand.FullName -ceq 'UnityEngine.Transform UnityEngine.Component::get_transform()' -and
        $_.Previous.Previous.OpCode.Code -eq 'Ldloc' -and $_.Previous.Previous.Operand.VariableType.FullName -ceq 'HeroController' -and
        $_.Next.OpCode.Code -eq 'Stloc' -and $_.Next.Operand.VariableType.FullName -ceq 'UnityEngine.Vector3'
    })
    if ($position.Count -ne 1) { throw 'Tink hero position read changed' }
    $shake = $il.Where({
        $_.OpCode.Code -eq 'Ldarg' -and $_.Operand.Index -eq 1 -and
        $_.Next.OpCode.Code -eq 'Ldloc' -and $_.Next.Operand.VariableType.FullName -ceq 'System.Boolean' -and
        $_.Next.Next.OpCode.Code -eq 'And' -and $_.Next.Next.Next.OpCode.Code -eq 'Brfalse'
    })
    if ($shake.Count -ne 1) { throw 'Tink camera shake condition changed' }
    foreach ($call in 'RecoilLeft', 'RecoilDown', 'RecoilRight') {
        $recoil = $il.Where({
            $_.OpCode.Code -eq 'Ldfld' -and $_.Operand.FullName -ceq 'System.Boolean TinkEffect::RecoilHero' -and
            $_.Next.OpCode.Code -eq 'Brfalse' -and
            $_.Next.Next.OpCode.Code -eq 'Ldloc' -and $_.Next.Next.Operand.VariableType.FullName -ceq 'HeroController' -and
            $_.Next.Next.Next.OpCode.Code -eq 'Callvirt' -and $_.Next.Next.Next.Operand.FullName -ceq "System.Void HeroController::$call()"
        })
        if ($recoil.Count -ne 1) { throw "Tink $call condition changed" }
    }
    $event = $il.Where({
        $_.OpCode.Code -eq 'Ldfld' -and $_.Operand.FullName -ceq 'System.Boolean TinkEffect::sendFSMEvent' -and
        $_.Next.OpCode.Code -eq 'Brfalse'
    })
    $responder = $il.Where({
        $_.OpCode.Code -eq 'Callvirt' -and $_.Operand.FullName -ceq 'System.Void ITinkResponder::Tinked()'
    })
    if ($event.Count -ne 1 -or $responder.Count -ne 1) { throw 'Tink responder or FSM condition changed' }
    $hook = $patcher.Methods.Where({$_.Name -ceq 'TinkEffectOnTriggerEnter2D'})
    if ($hook.Count -ne 1) { throw 'Missing tink manipulator' }
    $fixed = $hook[0].Body.Instructions.Where({
        $_.Operand.DeclaringType.FullName -ceq 'Mono.Cecil.Cil.OpCodes' -and
        $_.Operand.Name -like 'Stloc*' -and $_.Next.OpCode.Code -like 'Ldc_I4*'
    })
    if ($fixed.Count) { throw "Tink hook writes a fixed local ($($fixed[0].Next)), hero position uses $($position[0].Next)" }
}

$resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($managed)
$resolver.AddSearchDirectory($core)
$options = [Mono.Cecil.ReaderParameters]::new()
$options.AssemblyResolver = $resolver
$game = [Mono.Cecil.ModuleDefinition]::ReadModule((Join-Path $managed 'Assembly-CSharp.dll'), $options)
$plugin = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path -LiteralPath $Mod).Path, $options)
try {
    $version = $game.GetType('Constants').Fields.Where({$_.Name -eq 'GAME_VERSION'})[0].Constant
    $builtFor = $plugin.GetType('SSMP.Util.GameVersion').Fields.Where({$_.Name -eq 'BuiltFor'})[0].Constant
    if ([string]::IsNullOrWhiteSpace($version) -or [string]::IsNullOrWhiteSpace($builtFor)) {
        throw 'Missing game version or mod build target'
    }
    if ($version -ne $builtFor) {
        Write-Warning "Game $version differs from mod target $builtFor. Continuing compatibility checks."
    }
    $refs = $plugin.GetMemberReferences().Where({
        $_.DeclaringType.Scope.Name -match '^(Assembly-CSharp|TeamCherry|UnityEngine|PlayMaker)'
    })
    if (!$refs.Count) { throw 'Missing game references' }
    foreach ($member in $refs) {
        # Cecil looks up array methods on the element type, where an unrelated constructor can match.
        if ($member.DeclaringType.IsArray) {
            if (!(Test-ArrayMethod $member)) { throw "Invalid array method $($member.FullName)" }
        } elseif (!$member.Resolve()) { throw "Missing game member $($member.FullName)" }
    }
    $patcher = $plugin.GetType('SSMP.Game.Client.GamePatcher')
    Assert-AnimationHooks $plugin
    Assert-TinkHook $game $patcher
    $map = $game.GetType('GameMap')
    $quick = $map.Methods.Where({$_.Name -ceq 'TryOpenQuickMap'})[0]
    $compass = $quick.Body.Instructions.Where({
        $_.Operand.DeclaringType.Name -ceq 'GameMap' -and $_.Operand.Name -clike 'PositionCompassAndCorpse*'
    })
    if ($compass.Count -ne 1) { throw 'Quick map compass call changed' }
    $target = $compass[0].Operand.Resolve()
    $wide = $game.GetType('InventoryWideMap').Methods.Where({$_.Name -ceq 'UpdatePositions'})[0]
    $mapErrors = @(
        $world = $map.Methods.Where({$_.Name -ceq 'WorldMap'})[0]
        $place = $map.Methods.Where({$_.Name -ceq 'PositionCompassAndCorpse'})[0]
        if ($world.Body.Instructions.Operand -notcontains $target -and
            !($world.Body.Instructions.Operand -contains $place -and $place.Body.Instructions.Operand -contains $target)) {
            'Zoomed map bypasses the quick map compass hook'
        }
        foreach ($method in $target, $wide) {
            $il = $method.Body.Instructions
            if (!$il.Where({$_.Operand.FullName -ceq 'ToolItem GlobalSettings.Gameplay::get_CompassTool()' -and
                             $_.Next.OpCode.Code -like 'Stloc*'}) -or
                !$il.Where({$_.Operand.FullName -ceq 'System.Boolean ToolBase::get_IsEquipped()' -and
                             $_.Previous.OpCode.Code -like 'Ldloc*'})) {
                "Missing compass equipment check in $($method.FullName)"
            }
        }
        $events = $plugin.GetType('SSMP.Hooks.EventHooks')
        foreach ($registration in $events.Methods.Where({$_.Name -ceq 'Initialize'})[0],
                                   $patcher.Methods.Where({$_.Name -ceq 'RegisterMapCompassHooks'})[0]) {
            $il = $registration.Body.Instructions
            if ($il.Operand.Name -ccontains 'get_MapCompassMethod') {
                $il = $events.Methods.Where({$_.Name -ceq 'get_MapCompassMethod'})[0].Body.Instructions
            }
            $names = $il.Where({$_.OpCode.Code -eq 'Ldstr' -and $_.Operand -clike 'PositionCompassAndCorpse*'}).Operand
            $available = $map.Methods.Where({$_.HasThis -and !$_.HasParameters}).Name
            $selected = @($names | Where-Object { $available -ccontains $_ })[0]
            if ($selected -cne $target.Name) {
                "$($registration.Name) targets '$selected' but TryOpenQuickMap calls '$($target.Name)'"
            }
        }
        $manager = $plugin.GetType('SSMP.Game.Client.MapManager')
        $overview = $manager.Methods.Where({$_.Name -ceq 'OnWideMapPositions'})[0]
        $projection = $overview.Body.Instructions.Where({$_.Operand.Name -ceq 'PositionWideIcon'}).Operand
        if ($overview.Body.Instructions.Operand.Name -cnotcontains '_mapEntries' -or
            $projection.Body.Instructions.Operand.Name -cnotcontains 'GetPositionLocalBounds' -or
            $projection.Body.Instructions.Operand.Name -cnotcontains 'GetClosestNodePosLocalBounds') {
            'World overview does not project teammate map entries'
        }
    )
    if ($mapErrors.Count) { throw ($mapErrors -join [Environment]::NewLine) }
    $combatErrors = @(
        $hits = $plugin.GetType('SSMP.Game.Client.Save.CoopHits')
        $bounce = $hits.Methods.Where({$_.Name -ceq 'OnObjectBounce'})[0].Body.Instructions
        $owner = $bounce.Where({$_.Operand.Name -ceq 'Owning'})[0]
        $roll = $bounce.Where({$_.Operand.Name -ceq 'RollForBounce'})[0]
        $alive = $bounce.Where({
            $_.Offset -gt $owner.Offset -and $_.Offset -lt $roll.Offset -and
            $_.Operand.DeclaringType.FullName -ceq 'UnityEngine.Object' -and
            $_.Operand.Name -cin 'op_Inequality', 'op_Implicit'
        })
        if (!$owner -or !$roll -or $alive.Count -ne 1 -or $alive[0].Next.OpCode.Code -notlike 'Brfalse*' -or
            $alive[0].Next.Operand.Offset -le $roll.Offset -or !$bounce.Where({
                $_.Offset -ge $alive[0].Next.Operand.Offset -and $_.Operand.Name -ceq 'Invoke'
            })) {
            'A destroyed bounce owner must skip RollForBounce and reach the original collision handler'
        }
        $save = $plugin.GetType('SSMP.Game.Client.Save.CoopSave')
        $member = $save.NestedTypes.Where({$_.Name -ceq 'QuickMember'})[0]
        $capture = $save.Methods.Where({$_.Name -ceq 'CaptureQuickMember'})[0].Body.Instructions
        $position = $member.Methods.Where({$_.Name -ceq 'PositionOnly'})[0].Body.Instructions
        $place = $save.Methods.Where({$_.Name -ceq 'PlaceAtAnchor'})[0].Body.Instructions
        $start = $save.Methods.Where({$_.Name -ceq 'StartCheckpoint'})[0].Body.Instructions
        if ($capture.Operand.Name -cnotcontains 'set_EntryGate' -or $capture.Operand.Name -cnotcontains 'CheckpointGate' -or
            $place.Operand.Name -cnotcontains 'get_EntryGate' -or $start.Operand.Name -cnotcontains 'CheckpointGate' -or
            $position.Operand.Name -cnotcontains 'get_EntryGate' -or $position.Operand.Name -cnotcontains 'set_EntryGate') {
            'Quick load and death return lose the real entrance needed for a boss checkpoint after dreamGate'
        }
        $leave = $save.Methods.Where({$_.Name -ceq 'LeaveBossFight'})[0].Body.Instructions
        $door = $save.Methods.Where({$_.Name -ceq 'FindDoor'})[0].Body.Instructions
        if ($start.Operand.Name -cnotcontains 'FindDoor' -or $leave.Operand.Name -cnotcontains 'FindDoor' -or
            $door.Operand.Name -cnotcontains '_anchorEntry') {
            'After an anchor return the checkpoint and disconnect exit must both reject same-name doors in unrelated scenes'
        }
        $tick = $game.GetType('TagDamageTaker').Methods.Where({$_.FullName -ceq 'System.Void TagDamageTaker::Tick(System.Boolean)'})[0]
        $count = $tick.Body.Instructions.Where({
            $_.Operand.Name -ceq 'taggedDamage' -and $_.Next.Operand.Name -ceq 'get_Count'
        })
        $hit = $tick.Body.Instructions.Where({$_.Operand.FullName -ceq 'System.Void DamageTag::OnHit(ITagDamageTakerOwner)'})
        $loop = $tick.Body.ExceptionHandlers.Where({
            $_.HandlerType -eq 'Finally' -and $_.TryStart.Offset -lt $hit[0].Offset -and
            $_.TryEnd.Offset -gt $hit[0].Offset -and $_.TryEnd.Previous.OpCode.Code -like 'Leave*' -and
            $_.TryEnd.Previous.Previous.OpCode.Code -like 'Brtrue*' -and
            $_.TryEnd.Previous.Previous.Previous.Operand.Name -ceq 'MoveNext'
        })
        $tags = $hits.Methods.Where({$_.Name -ceq 'RegisterOwnTagHooks'})[0].Body.Instructions
        if (!$count -or $hit.Count -ne 1 -or $loop.Count -ne 1 -or $tags.Operand -cnotcontains 'Tick' -or
            $tags.Operand.Name -cnotcontains 'GuardTagTick') {
            'A lethal tag can clear taggedDamage during OnHit before the next MoveNext without a guarded loop exit'
        }
    )
    if ($combatErrors.Count) { throw ($combatErrors -join [Environment]::NewLine) }
    $hooks = @(
        "GameMap $($target.Name) OnGameMapPositionCompassAndCorpse"
        'InventoryWideMap UpdatePositions OnInventoryWideMapUpdatePositions'
        'HeroController Die OnHeroControllerDie'
        'HeroController UseDeepPearl OnDeepPearl'
        'HeroController TakeDamage OnTakeDamage'
        'HeroController DoSpecialDamage OnSpecialDamage'
        'HeroController TickFrostEffect OnTickBuildup'
        'HeroController TickSaltEffect OnTickBuildup'
        'HeroNailImbuement SetElement OnImbue'
        'BouncePod SendInertHit OnPodInertHit'
        'ObjectBounce OnCollisionEnter2D OnObjectBounce'
        'DamageTag OnHit OnTagTick'
    )
    $methods = $plugin.GetTypes().Methods
    foreach ($hook in $hooks) {
        $type, $name, $handler = $hook.Split(' ')
        $targets = $game.GetType($type).Methods.Where({$_.Name -ceq $name})
        $handlers = $methods.Where({$_.Name -ceq $handler -and $_.Parameters[1].ParameterType.FullName -ceq $type})
        if ($targets.Count -ne 1 -or $handlers.Count -ne 1) { throw "Missing or ambiguous hook $hook" }
        $target = $targets[0]
        $method = $handlers[0]
        $expected = @($type) + @($target.Parameters | ForEach-Object { $_.ParameterType.FullName })
        $actual = @($method.Parameters | Select-Object -Skip 1 | ForEach-Object { $_.ParameterType.FullName })
        $orig = $method.Parameters[0].ParameterType.GenericArguments.FullName
        if (($actual -join ',') -cne ($expected -join ',') -or $method.ReturnType.FullName -cne $target.ReturnType.FullName) {
            throw "Hook signature mismatch $hook"
        }
        if ($target.ReturnType.FullName -cne 'System.Void') { $expected += $target.ReturnType.FullName }
        if (($orig -join ',') -cne ($expected -join ',')) { throw "Original delegate mismatch $hook" }
    }
    $update = $game.GetType('GameManager').Methods.Where({$_.Name -ceq 'Update'})
    if ($update.Count -ne 1) { throw 'Missing or ambiguous GameManager.Update' }
    $timer = $update[0].Body.Instructions.Where({
        $_.OpCode.Code -eq 'Ldflda' -and $_.Operand.FullName -ceq 'System.Single GameManager::sessionPlayTimer' -and
        $_.Previous.OpCode.Code -eq 'Ldarg_0' -and $_.Previous.Previous.OpCode.Code -eq 'Ldarg_0' -and
        $_.Next.OpCode.Code -eq 'Call' -and $_.Next.Operand.FullName -ceq 'System.Void GameManager::IncreaseGameTimer(System.Single&)'
    })
    if ($timer.Count -ne 1) { throw 'Room pause session timer hook target changed' }
    Write-Output "Silksong $version, $($refs.Count) member references, $($hooks.Count) hook signatures, tink, map compass, session timer, bounce, anchor and tag checks matched."
} finally {
    $plugin.Dispose()
    $game.Dispose()
    $resolver.Dispose()
}
