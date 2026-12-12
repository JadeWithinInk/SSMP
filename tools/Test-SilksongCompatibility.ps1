param(
    [Parameter(Mandatory)][string]$GameRoot,
    [string]$Mod = "$PSScriptRoot/../bin/Release/netstandard2.1/SSMP.dll"
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameRoot 'Hollow Knight Silksong_Data/Managed'
$core = Join-Path $GameRoot 'BepInEx/core'
Add-Type -LiteralPath (Join-Path $core 'Mono.Cecil.dll')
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
    if ($version -ne $builtFor) { throw "Game $version differs from target $builtFor" }
    $refs = $plugin.GetMemberReferences().Where({
        $_.DeclaringType.Scope.Name -match '^(Assembly-CSharp|TeamCherry|UnityEngine|PlayMaker)'
    })
    if (!$refs.Count) { throw 'Missing game references' }
    foreach ($member in $refs) {
        if (!$member.Resolve()) { throw "Missing game member $($member.FullName)" }
    }
    $hooks = @(
        'HeroController Die OnHeroControllerDie'
        'HeroController UseDeepPearl OnDeepPearl'
        'HeroController TakeDamage OnTakeDamage'
        'HeroController DoSpecialDamage OnSpecialDamage'
        'HeroController TickFrostEffect OnTickBuildup'
        'HeroController TickSaltEffect OnTickBuildup'
        'HeroNailImbuement SetElement OnImbue'
        'BouncePod SendInertHit OnPodInertHit'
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
    Write-Output "Silksong $version, $($refs.Count) member references, $($hooks.Count) hook signatures and session timer matched."
} finally {
    $plugin.Dispose()
    $game.Dispose()
    $resolver.Dispose()
}
