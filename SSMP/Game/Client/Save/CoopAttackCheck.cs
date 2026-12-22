using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SSMP.Game.Client.Entity;
using SSMP.Logging;
using SSMP.Networking.Client;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using UnityEngine.SceneManagement;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

/// <summary>
/// Compares, between the games of the players in the same room, when and where the things that can hurt a player come
/// up (USER 10-13, "先清查，再做对比"). A difference of a moment, like a burst that showed in one game where the partner
/// stood unharmed in the other, is over before anyone can see it, and the state of the room that
/// <see cref="CoopStateCheck"/> compares is the same again after it. So each game writes down every thing that can
/// hurt a player as it comes up, sends what it wrote down to the members in the room every second, and writes to the
/// log what could not be paired, or came up in another place in each. Nothing of the game is changed.
///
/// A thing that can hurt a player is a DamageHero, which the game keeps a list of (DamageHero._damageHeroes); it comes
/// up when it, its object and its collider are all switched on, after being off for more than a moment. Each thing has
/// two names, both the same in every game: one that tells it apart, which pairs it with its twin in another game - the
/// key of the thrown thing it is a part of (see <see cref="ThrownThings"/>), the place of the creature it is a part of
/// (see <see cref="OwnCreatures"/>), what was spawned, or its path in the room - and one for the log, which is the same
/// for every throw or creature of a kind, so that the log counts them under one name rather than writing each down. The
/// same thing comes up in two games a little apart, as a creature that follows the game that runs the room is behind it
/// by the time a word takes, and a game stands still for a moment when its player is hit; so the two count as one when
/// they came up within a moment of each other, by the clocks of the two games set side by side with the words between
/// them.
/// </summary>
internal class CoopAttackCheck {
    /// <summary>
    /// How long after entering a room things are first watched, in seconds, so that the room has settled.
    /// </summary>
    private const float SettleTime = 2f;

    /// <summary>
    /// How often what came up goes to the members in the room, in seconds.
    /// </summary>
    private const float BatchInterval = 1f;

    /// <summary>
    /// How many things that came up one word carries at most. The rest are only counted, and the other game does not
    /// judge the time of that word.
    /// </summary>
    private const int MaxPerBatch = 100;

    /// <summary>
    /// How far apart in time the same thing may come up in two games, in seconds, besides the time words take there
    /// and back between the two games.
    /// </summary>
    private const float BaseWindow = 0.6f;

    /// <summary>
    /// The most that the time words take there and back widens <see cref="BaseWindow"/> by, in seconds.
    /// </summary>
    private const float MaxRoundTrip = 1.5f;

    /// <summary>
    /// How far apart the same thing may come up in two games, in units of the room. A creature that moves fast is a
    /// little behind, and a thing that flies is a little further along in one of them.
    /// </summary>
    private const float PlaceTolerance = 3f;

    /// <summary>
    /// How long a thing of the room has to be off before it comes up again, in seconds, so that one that flickers
    /// counts once. A spawned one comes up each time: which of the spawned objects of a pool a game takes again is its
    /// own, so one game could take back one that just went off where the other takes another.
    /// </summary>
    private const float FlickerTime = 0.15f;

    /// <summary>
    /// How long what came up is kept for comparing, in seconds.
    /// </summary>
    private const float KeepTime = 20f;

    /// <summary>
    /// How often what came up is compared, in seconds.
    /// </summary>
    private const float JudgeInterval = 0.25f;

    /// <summary>
    /// How many readings of the difference between the clocks of this game and a member's are kept, the smallest of
    /// which counts: the one that took the least time on the way.
    /// </summary>
    private const int ClockReadings = 30;

    /// <summary>
    /// How many of the last pairs tell how far behind the things of a member's game usually come up.
    /// </summary>
    private const int LagReadings = 15;

    /// <summary>
    /// How long one look at everything that can hurt may take before it is written down, in milliseconds.
    /// </summary>
    private const double SlowLookMs = 1.0;

    /// <summary>
    /// How many names each list of the end of a visit shows.
    /// </summary>
    private const int MaxListed = 10;

    /// <summary>
    /// The net client for sending what came up.
    /// </summary>
    private readonly NetClient _netClient;

    /// <summary>
    /// The data of the other players, by ID.
    /// </summary>
    private readonly Dictionary<ushort, ClientPlayerData> _playerData;

    /// <summary>
    /// The entity manager, which says whether this game runs the room.
    /// </summary>
    private readonly EntityManager _entityManager;

    /// <summary>
    /// The IDs of the members of the checked save.
    /// </summary>
    private readonly Func<IReadOnlyCollection<ushort>> _getMembers;

    /// <summary>
    /// A number that this run of the game puts on its words, so that a member can tell when the game started over.
    /// </summary>
    private readonly uint _runId = (uint) new System.Random().Next();

    /// <summary>
    /// Whether each thing that can hurt was on at the last look, and when it went off.
    /// </summary>
    private readonly Dictionary<DamageHero, Watch> _watches = new();

    /// <summary>
    /// The things that can hurt that were destroyed, to forget after a look.
    /// </summary>
    private readonly List<DamageHero> _gone = [];

    /// <summary>
    /// The things that came up in a look, which are written down after it.
    /// </summary>
    private readonly List<DamageHero> _cameUp = [];
    private readonly List<(DamageHero Attack, string Source)> _opened = [];

    /// <summary>
    /// When the current room was entered.
    /// </summary>
    private float _sceneEnteredAt;

    /// <summary>
    /// The room watched together with members, or null while none is.
    /// </summary>
    private string? _visitScene;

    /// <summary>
    /// When the watching of the room began.
    /// </summary>
    private float _visitStart;

    /// <summary>
    /// How many things came up here in the room.
    /// </summary>
    private int _visitCount;

    /// <summary>
    /// How many things came up here in the room that the words could not carry.
    /// </summary>
    private int _visitDropped;

    /// <summary>
    /// The times of this game's words that could not carry all that came up here, by its clock: what came up in a
    /// member's game then is not judged, since what was left out here may have been it.
    /// </summary>
    private readonly List<(float From, float To)> _ownGaps = [];

    /// <summary>
    /// Whether a look took long, which is written down once a visit.
    /// </summary>
    private bool _saidSlow;

    /// <summary>
    /// The things that came up here, in the order they came up.
    /// </summary>
    private readonly List<Appearance> _here = [];
    private readonly HashSet<Appearance> _deferred = [];

    /// <summary>
    /// The things that came up here since the last word.
    /// </summary>
    private readonly List<Appearance> _unsent = [];

    /// <summary>
    /// When the time that the next word covers began.
    /// </summary>
    private float _batchStart;

    /// <summary>
    /// When the next word goes.
    /// </summary>
    private float _nextBatch;

    /// <summary>
    /// The number of the last word.
    /// </summary>
    private uint _batchSeq;

    /// <summary>
    /// How many things came up since the last word that it could not carry.
    /// </summary>
    private int _dropped;

    /// <summary>
    /// The names that each member got the text of in this visit, by their hashes.
    /// </summary>
    private readonly Dictionary<ushort, HashSet<uint>> _namesSent = new();

    /// <summary>
    /// What is known of the game of each member beyond a visit, by their ID: the text of its names and how its clock
    /// stands to this one's.
    /// </summary>
    private readonly Dictionary<ushort, MemberGame> _memberGames = new();

    internal uint RunId => _runId;

    internal float? ClashClockOffset(ushort player, uint run) {
        if (!_memberGames.TryGetValue(player, out var game) || game.Combat.RunId != run || !game.Combat.Ready) {
            return null;
        }
        var roundTrip = (_netClient.UpdateManager.AverageRtt + game.Combat.RoundTrip) / 1000f;
        return roundTrip > 0f && roundTrip <= MaxRoundTrip ? game.Combat.Offset - roundTrip * 0.5f : null;
    }

    /// <summary>
    /// What each member's game said came up in the room, by their ID.
    /// </summary>
    private readonly Dictionary<ushort, Partner> _partners = new();

    /// <summary>
    /// The room that each member's game watched while this one watched another, by their ID.
    /// </summary>
    private readonly Dictionary<ushort, string> _otherScenes = new();

    /// <summary>
    /// The members whose players are in the room of the local player, found each frame.
    /// </summary>
    private readonly List<ushort> _membersHere = [];

    /// <summary>
    /// When what came up is next compared.
    /// </summary>
    private float _nextJudge;

    /// <summary>
    /// The state machines of an object, read without making a new list each time.
    /// </summary>
    private readonly List<PlayMakerFSM> _fsms = [];

    /// <summary>
    /// Builds the lines of the log.
    /// </summary>
    private readonly StringBuilder _builder = new();

    /// <summary>
    /// Builds what is said of a thing as it comes up.
    /// </summary>
    private readonly StringBuilder _contextBuilder = new();

    /// <summary>
    /// Times a look at everything that can hurt.
    /// </summary>
    private readonly Stopwatch _stopwatch = new();

    /// <summary>
    /// Whether an error was written down in this room, so that it is written once.
    /// </summary>
    private bool _failed;

    public CoopAttackCheck(
        NetClient netClient,
        Dictionary<ushort, ClientPlayerData> playerData,
        EntityManager entityManager,
        Func<IReadOnlyCollection<ushort>> getMembers
    ) {
        _netClient = netClient;
        _playerData = playerData;
        _entityManager = entityManager;
        _getMembers = getMembers;
    }

    /// <summary>
    /// Starts watching rooms.
    /// </summary>
    public void RegisterHooks() {
        SceneManager.activeSceneChanged += OnSceneChanged;
        MonoBehaviourUtil.Instance.OnLateUpdateEvent += OnLateUpdate;
        ForgetRoom();
    }

    /// <summary>
    /// Stops watching rooms.
    /// </summary>
    public void DeregisterHooks() {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        MonoBehaviourUtil.Instance.OnLateUpdateEvent -= OnLateUpdate;
        EndVisit();
        ForgetRoom();
        _memberGames.Clear();
    }

    /// <summary>
    /// Forgets the room that was left and starts waiting for the new one to settle.
    /// </summary>
    private void OnSceneChanged(Scene from, Scene to) {
        EndVisit();
        ForgetRoom();
    }

    /// <summary>
    /// Forgets everything watched in the current room.
    /// </summary>
    private void ForgetRoom() {
        _watches.Clear();
        _opened.Clear();
        _sceneEnteredAt = Time.unscaledTime;
        _failed = false;
    }

    /// <summary>
    /// Watches the room while members are in it, after everything of the frame moved.
    /// </summary>
    private void OnLateUpdate() {
        try {
            Update();
        } catch (Exception e) {
            Fail($"The watching of the room failed:\n{e}");
        }
    }

    /// <summary>
    /// Writes down an error the first time one happens in a room.
    /// </summary>
    private void Fail(string message) {
        if (!_failed) {
            _failed = true;
            Logger.Error($"[Attacks] {message}");
        }
    }

    /// <summary>
    /// The members whose players are in the room of the local player.
    /// </summary>
    private List<ushort> GetMembersHere() {
        _membersHere.Clear();
        foreach (var id in _getMembers()) {
            if (_playerData.TryGetValue(id, out var member) && member.IsInLocalScene) {
                _membersHere.Add(id);
            }
        }

        return _membersHere;
    }

    /// <summary>
    /// Watches what comes up, sends it and compares it, while members are in the room and it settled.
    /// </summary>
    private void Update() {
        var now = Time.unscaledTime;
        var hero = HeroController.SilentInstance;
        var members = GetMembersHere();
        if (members.Count == 0 || !_netClient.IsConnected || hero == null || hero.cState.transitioning ||
            now < _sceneEnteredAt + SettleTime) {
            EndVisit();
            return;
        }

        if (_visitScene == null) {
            StartVisit(now);
            return;
        }

        Look(now);

        if (now >= _nextBatch) {
            SendBatch(now, members);
        }

        if (now >= _nextJudge) {
            _nextJudge = now + JudgeInterval;
            Judge(now);
        }
    }

    /// <summary>
    /// Starts watching the room together with the members in it: what is on now counts as on from before, so that only
    /// what comes up from here on is compared.
    /// </summary>
    private void StartVisit(float now) {
        _visitScene = SceneManager.GetActiveScene().name;
        _visitStart = now;
        _visitCount = 0;
        _visitDropped = 0;
        _ownGaps.Clear();
        _saidSlow = false;
        _here.Clear();
        _unsent.Clear();
        _namesSent.Clear();
        _partners.Clear();
        _otherScenes.Clear();
        _batchStart = now;
        _nextBatch = now + BatchInterval;
        _nextJudge = now + JudgeInterval;
        _dropped = 0;

        _watches.Clear();
        var on = 0;
        foreach (var damager in DamageHero._damageHeroes.Values) {
            if (damager != null) {
                var watch = new Watch { On = IsOn(damager) };
                _watches[damager] = watch;
                on += watch.On ? 1 : 0;
            }
        }

        Logger.Info(
            $"[Attacks] Watching {_visitScene} with the members in it: {_watches.Count} things that can hurt are " +
            $"known to the game, kept ones of other rooms too, {on} of them on now"
        );
    }

    /// <summary>
    /// Whether a thing can hurt a player now: it, its object and its collider are switched on.
    /// </summary>
    private static bool IsOn(DamageHero damager) {
        if (!damager.isActiveAndEnabled) {
            return false;
        }

        var collider = damager.collider;
        return collider == null || collider.enabled;
    }

    /// <summary>
    /// Looks at every thing that can hurt, and writes down each that came up since the last look.
    /// </summary>
    private void Look(float now) {
        _stopwatch.Restart();
        _opened.Clear();
        var survey = CombatSurvey.Enabled;
        foreach (var pair in DamageHero._damageHeroes) {
            var damager = pair.Value;
            if (damager == null) {
                if (!ReferenceEquals(damager, null)) {
                    _gone.Add(damager);
                }

                continue;
            }

            var on = IsOn(damager);
            if (!_watches.TryGetValue(damager, out var watch)) {
                // One made since the last look, which comes up if it is on
                watch = new Watch();
                _watches[damager] = watch;
            }

            if (on && !watch.On &&
                (watch.OffAt < 0f || now - watch.OffAt >= FlickerTime || IsSpawned(damager, watch))) {
                _cameUp.Add(damager);
                watch.Gate = null;
            } else {
                if (!on && watch.On) watch.OffAt = now;
                if (survey && (on || watch.On) && watch.Gate is { } gate && gate.Opened(damager, on)) {
                    _opened.Add((damager, gate.Source));
                }
            }

            watch.On = on;
        }

        // After the look, so that nothing called for one can change the list of the game while it is being read
        foreach (var damager in _cameUp) {
            ComeUp(damager, now);
        }

        _cameUp.Clear();
        foreach (var (attack, source) in _opened) {
            if (attack == null) continue;
            Logger.Info($"[CombatFlow] damage-gate-sample scene='{_visitScene}' source='{source}' " +
                $"instance={attack.GetInstanceID()} frame={Time.frameCount} t={now:F3} damage={attack.damageDealt}");
        }

        // The game takes destroyed ones off its list itself; these are the ones it left
        foreach (var damager in _gone) {
            _watches.Remove(damager);
        }

        _gone.Clear();
        if (_watches.Count > DamageHero._damageHeroes.Count * 2 + 64) {
            ForgetDestroyedWatches();
        }

        _stopwatch.Stop();
        if (!_saidSlow && _stopwatch.Elapsed.TotalMilliseconds >= SlowLookMs) {
            _saidSlow = true;
            Logger.Info(
                $"[Attacks] One look at the {DamageHero._damageHeroes.Count} things that can hurt took " +
                $"{_stopwatch.Elapsed.TotalMilliseconds.ToString("0.00", CultureInfo.InvariantCulture)} ms"
            );
        }
    }

    /// <summary>
    /// Whether a thing that can hurt is a part of something spawned or thrown, found once for each.
    /// </summary>
    private static bool IsSpawned(DamageHero damager, Watch watch) {
        if (watch.Spawned is { } spawned) {
            return spawned;
        }

        var found = ThrownThings.IsThrown(damager.gameObject);
        for (var current = damager.transform; !found && current != null; current = current.parent) {
            found = current.name.Contains("(Clone)");
        }

        watch.Spawned = found;
        return found;
    }

    /// <summary>
    /// Forgets the watches of things that were destroyed.
    /// </summary>
    private void ForgetDestroyedWatches() {
        foreach (var damager in _watches.Keys.ToList()) {
            if (damager == null) {
                _watches.Remove(damager!);
            }
        }
    }

    /// <summary>
    /// Writes down a thing that came up, unless it is a part of a player, or of something that each player has to
    /// themselves, which comes up in each game for its own player.
    /// </summary>
    private void ComeUp(DamageHero damager, float now) {
        if (damager == null || IsOfAPlayer(damager.transform) || IsPersonal(damager.transform)) {
            return;
        }

        if (_unsent.Count >= MaxPerBatch) {
            _dropped++;
            _visitDropped++;
            return;
        }

        var (pairKey, name, what) = NamesOf(damager.gameObject);
        var appearance = new Appearance(
            Hash(pairKey), name, Hash(name), now, damager.transform.position, Describe(damager, what)
        );
        _here.Add(appearance);
        _unsent.Add(appearance);
        _visitCount++;
        var survey = CombatSurvey.Enabled;
        var instance = survey ? $" instance={damager.GetInstanceID()}" : "";
        if (survey && ThrownThings.TryGetMark(damager.gameObject, out var mark) &&
            mark.gameObject.TryGetComponent<EnemyBullet>(out var bullet)) {
            var root = mark.transform.localScale;
            var speed = bullet.body != null ? bullet.body.linearVelocity.magnitude : float.NaN;
            instance += FormattableString.Invariant(
                $" bulletScale={bullet.scale:R} rootX={root.x:R} rootY={root.y:R} speed={speed:R}"
            );
        }
        Logger.Info($"[CombatFlow] damage-source-on scene='{_visitScene}' source='{pairKey}' " +
            $"frame={Time.frameCount} t={now:F3} damage={damager.damageDealt} position={appearance.Place}{instance}");
        if (survey) {
            var gate = _watches[damager].Gate = new DamageGate(pairKey);
            if (gate.Opened(damager, true)) _opened.Add((damager, pairKey));
        }
    }

    /// <summary>
    /// Whether an object is a part of something that each player has to themselves (see PersonalPlaces), or of what
    /// such a thing spawned, which is called after it: the spikes that a crystal creature bursts into.
    /// </summary>
    private static bool IsPersonal(Transform transform) {
        if (PersonalPlaces.IsThingPart(transform.gameObject)) {
            return true;
        }

        Transform? spawned = null;
        for (var current = transform; current != null; current = current.parent) {
            if (current.name.Contains("(Clone)")) {
                spawned = current;
            }
        }

        return spawned != null && PersonalPlaces.IsThingName(spawned.name, spawned.gameObject.scene);
    }

    /// <summary>
    /// Whether an object is a part of the local player or of the figure of another player.
    /// </summary>
    private bool IsOfAPlayer(Transform transform) {
        // Under the hero itself: a hero that rides something is under it, and the root of that holds the room
        var hero = HeroController.SilentInstance;
        if (hero != null && transform.IsChildOf(hero.transform)) {
            return true;
        }

        foreach (var member in _playerData.Values) {
            if (member.PlayerContainer != null && transform.IsChildOf(member.PlayerContainer.transform)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The names of a thing that can hurt, each the same in every game: the one that tells it apart, the one it is
    /// counted under in the log, and what it is a part of.
    /// </summary>
    private (string Pair, string Name, string What) NamesOf(GameObject gameObject) {
        // Each throw has a key of its own, which tells it apart; in the log the throws of a kind count as one
        if (ThrownThings.TryGetMark(gameObject, out var mark)) {
            var part = ScenePath.GetUnder(mark.transform, gameObject.transform);
            return (
                $"thrown {mark.Key}/{part}",
                $"thrown {WithoutClone(mark.gameObject.name)}/{part}",
                $"a part of a thing that a creature threw, {mark.Key}"
            );
        }

        // A creature by its place, which is the same in every game wherever each game keeps the creature and its parts
        if (OwnCreatures.Owning(gameObject) is { } creature && creature != null &&
            OwnCreatures.PathOf(gameObject) is { } at) {
            return (
                $"creature {at.Scene}|{at.Path}",
                $"creature {at.Scene}|{at.Path}",
                $"a part of the creature '{OwnCreatures.PlaceOf(creature)}'"
            );
        }

        // The outermost spawned object above it, whose name is the same in every game, unlike where it is kept
        Transform? spawned = null;
        for (var current = gameObject.transform; current != null; current = current.parent) {
            if (current.name.Contains("(Clone)")) {
                spawned = current;
            }
        }

        if (spawned != null) {
            var name = $"spawned {WithoutClone(spawned.name)}/" +
                       WithoutClone(ScenePath.GetUnder(spawned, gameObject.transform));
            return (DelayedSpawn.PairKey(_visitScene, name, spawned.position.x), name, "a part of something spawned");
        }

        var path = $"room {gameObject.scene.name}|{ScenePath.Get(gameObject.transform)}";
        return (path, path, "a part of the room");
    }

    /// <summary>
    /// A name without the mark that Unity puts on the objects it spawns.
    /// </summary>
    private static string WithoutClone(string name) {
        return name.Replace("(Clone)", "").Trim();
    }

    /// <summary>
    /// What is said of a thing as it came up, for the log: what it is a part of, how much it hurts, the states that the
    /// state machines of it and of what it is under were in, and where the players were.
    /// </summary>
    private string Describe(DamageHero damager, string what) {
        var text = _contextBuilder.Clear();
        text.Append(what).Append(", damage ").Append(damager.damageDealt).Append(' ').Append(damager.hazardType);

        var listed = 0;
        for (var current = damager.transform; current != null && listed < 3; current = current.parent) {
            current.GetComponents(_fsms);
            foreach (var fsm in _fsms) {
                if (listed++ == 3) {
                    break;
                }

                text.Append("; ");
                if (current != damager.transform) {
                    text.Append(current.name).Append(' ');
                }

                text.Append(fsm.FsmName).Append(" in ").Append(fsm.ActiveStateName);
            }
        }

        _fsms.Clear();

        var hero = HeroController.SilentInstance;
        if (hero != null) {
            text.Append("; this player at ").Append(Where(hero.transform.position));
        }

        foreach (var id in _getMembers()) {
            if (_playerData.TryGetValue(id, out var member) && member.IsInLocalScene && member.PlayerObject != null) {
                text.Append(", ").Append(member.Username).Append(" shown at ")
                    .Append(Where(member.PlayerObject.transform.position));
            }
        }

        return text.ToString();
    }

    #region Words between the games

    /// <summary>
    /// Sends the members in the room what came up since the last word, with the text of each name the member did not
    /// get yet in this visit. A word goes also when nothing came up, which tells the members that nothing did.
    /// </summary>
    private void SendBatch(float now, List<ushort> members) {
        foreach (var id in members) {
            if (!_namesSent.TryGetValue(id, out var sent)) {
                _namesSent[id] = sent = [];
            }

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(_runId);
            writer.Write(_batchSeq + 1);
            writer.Write(_visitScene!);
            writer.Write(_batchStart);
            writer.Write(now);
            writer.Write((ushort) System.Math.Min(_dropped, ushort.MaxValue));
            writer.Write((ushort) Mathf.Clamp(_netClient.UpdateManager.AverageRtt, 0, ushort.MaxValue));

            var names = new List<Appearance>();
            foreach (var appearance in _unsent) {
                if (sent.Add(appearance.NameHash)) {
                    names.Add(appearance);
                }
            }

            writer.Write((ushort) names.Count);
            foreach (var appearance in names) {
                writer.Write(appearance.NameHash);
                writer.Write(appearance.Name);
            }

            writer.Write((ushort) _unsent.Count);
            foreach (var appearance in _unsent) {
                writer.Write(appearance.PairHash);
                writer.Write(appearance.NameHash);
                writer.Write((ushort) Mathf.Clamp((appearance.Time - _batchStart) * 1000f, 0f, ushort.MaxValue));
                writer.Write(ToShort(appearance.Place.x));
                writer.Write(ToShort(appearance.Place.y));
            }

            writer.Flush();
            var data = stream.ToArray();
            if (data.Length > ushort.MaxValue) {
                Fail($"What came up was too long to send ({data.Length} bytes)");
                continue;
            }

            _netClient.UpdateManager.SetCoopCheckUpdate(new CoopCheckUpdate {
                TargetId = id,
                Kind = CoopCheckKind.Attacks,
                Data = data
            });
        }

        if (_dropped > 0) {
            _ownGaps.Add((_batchStart, now));
        }

        _batchSeq++;
        _unsent.Clear();
        _dropped = 0;
        _batchStart = now;
        _nextBatch = now + BatchInterval;
    }

    /// <summary>
    /// Takes what came up in the game of a member. The text of its names and the reading of its clock are kept also
    /// while this game does not watch the same room: a member already in a room sends its first word before the game of
    /// a player who comes in starts to watch, and that word carries the names of what was going on there.
    /// </summary>
    public void OnAttacks(CoopCheckUpdate update) {
        if (!_getMembers().Contains(update.PlayerId)) {
            return;
        }

        try {
            using var reader = new BinaryReader(new MemoryStream(update.Data));
            var runId = reader.ReadUInt32();
            var seq = reader.ReadUInt32();
            var scene = reader.ReadString();
            var start = reader.ReadSingle();
            var sentAt = reader.ReadSingle();
            var dropped = reader.ReadUInt16();
            var roundTrip = reader.ReadUInt16();

            if (!_memberGames.TryGetValue(update.PlayerId, out var game)) {
                _memberGames[update.PlayerId] = game = new MemberGame();
            }

            var previousRun = game.Diagnostic.RunId;
            float? truncatedEnd = dropped > 0 && scene == _visitScene ? sentAt : null;
            if (!game.Take(runId, seq, start, Time.unscaledTime - sentAt, roundTrip, truncatedEnd)) {
                return;
            }
            if (previousRun != runId) {
                _partners.Remove(update.PlayerId);
                _otherScenes.Remove(update.PlayerId);
            }

            var names = reader.ReadUInt16();
            for (var i = 0; i < names; i++) {
                var hash = reader.ReadUInt32();
                game.Names[hash] = reader.ReadString();
            }

            if (_visitScene == null || sentAt + game.Diagnostic.Offset < _visitStart) {
                return;
            }

            if (scene != _visitScene) {
                _otherScenes[update.PlayerId] = scene;
                return;
            }

            if (!_partners.TryGetValue(update.PlayerId, out var partner)) {
                _partners[update.PlayerId] = partner = new Partner(game);
            }

            var count = reader.ReadUInt16();
            var insert = partner.Theirs.Count;
            while (insert > 0 && partner.Theirs[insert - 1].Time > start) {
                insert--;
            }
            for (var i = 0; i < count; i++) {
                var pairHash = reader.ReadUInt32();
                var nameHash = reader.ReadUInt32();
                var time = start + reader.ReadUInt16() / 1000f;
                var place = new Vector2(FromShort(reader.ReadInt16()), FromShort(reader.ReadInt16()));
                partner.Theirs.Insert(insert++, new TheirAppearance(pairHash, nameHash, time, place, seq));
                partner.Count++;
            }
            partner.Coverage.Record(start, sentAt, dropped);
        } catch (Exception e) {
            Fail($"Could not read what came up in the game of a member:\n{e}");
        }
    }

    /// <summary>
    /// A coordinate of a place in tenths of a unit, as a word carries it.
    /// </summary>
    private static short ToShort(float value) {
        return (short) Mathf.Clamp(Mathf.Round(value * 10f), short.MinValue, short.MaxValue);
    }

    /// <summary>
    /// A coordinate of a place from tenths of a unit.
    /// </summary>
    private static float FromShort(short value) {
        return value / 10f;
    }

    #endregion

    #region Comparing

    /// <summary>
    /// How far apart in time the same thing may come up in this game and a member's, in seconds: words go through the
    /// server, so the time they take there and back between the two games is what each game takes to the server and
    /// back, which is nothing for the game that runs it.
    /// </summary>
    private float WindowWith(Partner partner) {
        var roundTrip = (_netClient.UpdateManager.AverageRtt + partner.Game.Diagnostic.RoundTrip) / 1000f;
        return BaseWindow + Mathf.Min(roundTrip, MaxRoundTrip);
    }

    /// <summary>
    /// Compares what came up here with what came up in the game of each member in the room: the two that came up
    /// within a moment of each other count as one, and what is left on one side once the other side can no longer
    /// have it is written to the log.
    /// </summary>
    private void Judge(float now) {
        _here.RemoveAll(ours => Expired(ours.Time, now, local: true));
        _ownGaps.RemoveAll(gap => ForgetRemote(gap.To, now, false));
        foreach (var pair in _partners) {
            var partner = pair.Value;
            partner.Theirs.RemoveAll(theirs => {
                if (!theirs.Done && partner.Game.Diagnostic.BeforeVisit(theirs.Time, _visitStart)) {
                    partner.Count--;
                    return true;
                }
                return ForgetRemote(theirs.Time + partner.Offset, now, theirs.Done);
            });
            if (!partner.Game.Diagnostic.Ready) {
                continue;
            }
            var window = WindowWith(partner);
            _deferred.Clear();
            JudgeTheirs(pair.Key, partner, now, window);
            JudgeOurs(pair.Key, partner, now, window);
        }
        _deferred.Clear();
    }

    /// <summary>
    /// Pairs each thing that came up in the game of a member, once all that can pair with it here came up, with the one
    /// of the same name here that came up nearest to when the member's things usually come up here, and writes down a
    /// pair that came up far apart. Unmatched things are only reported for times fully watched and kept here.
    /// </summary>
    private void JudgeTheirs(ushort id, Partner partner, float now, float window) {
        foreach (var theirs in partner.Theirs) {
            if (theirs.Done) {
                continue;
            }

            var at = theirs.Time + partner.Offset;
            if (now < at + window + JudgeInterval) {
                break;
            }

            var expected = at + partner.Lag;
            Appearance? found = null;
            var nearest = float.MaxValue;
            var waiting = !CanPair(at, now, window, _ownGaps, _dropped > 0 ? _batchStart : null);
            for (var i = FirstHereFrom(at - window); i < _here.Count; i++) {
                var ours = _here[i];
                if (ours.Time > at + window) {
                    break;
                }

                if (ours.PairHash != theirs.PairHash || ours.IsDoneFor(id)) continue;
                if (found == null && !waiting) {
                    waiting = _deferred.Contains(ours) ||
                              partner.Game.MissingBefore(theirs.Batch, ours.Time, window, _visitStart);
                }
                if (waiting) {
                    _deferred.Add(ours);
                    continue;
                }
                var score = DelayedSpawn.PairScore(_visitScene, ours.Name, System.Math.Abs(ours.Time - expected),
                    ours.Place.x - theirs.Place.x, PlaceTolerance);
                if (score < nearest) {
                    found = ours;
                    nearest = score;
                }
            }

            if (waiting) {
                continue;
            }
            theirs.Done = true;
            if (found != null) {
                found.SetDoneFor(id);
                partner.Matched++;
                partner.NoteLag(found.Time - at);
                var distance = Vector2.Distance(found.Place, theirs.Place);
                if (distance > PlaceTolerance) {
                    OnMoved(id, partner, found, theirs, distance, found.Time - at);
                }

                continue;
            }

            if (at >= _visitStart + window && WindowKept(at, window, now)) {
                OnOnlyThere(id, partner, theirs, at, now);
            }
        }
    }

    /// <summary>
    /// The index of the first thing that came up here at or after a time. What came up here is in the order it came up.
    /// </summary>
    private int FirstHereFrom(float time) {
        var low = 0;
        var high = _here.Count;
        while (low < high) {
            var middle = (low + high) / 2;
            if (_here[middle].Time < time) {
                low = middle + 1;
            } else {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>
    /// Writes down each thing that came up here and not in the game of a member, once the member's words cover the
    /// time it could have come up there and everything of theirs that could pair with it was paired. One from before
    /// the member's game watched the room, or from a time its words did not cover in full, is left alone.
    /// </summary>
    private void JudgeOurs(ushort id, Partner partner, float now, float window) {
        foreach (var ours in _here) {
            if (ours.IsDoneFor(id)) {
                continue;
            }

            if (now < ours.Time + 2f * window + JudgeInterval) {
                break;
            }

            if (WindowKept(ours.Time, window, now) && !_deferred.Contains(ours) &&
                partner.Coverage.Covers(ours.Time, window, partner.Offset)) {
                ours.SetDoneFor(id);
                OnOnlyHere(id, partner, ours, now);
            }
        }
    }

    internal static bool Expired(float at, float now, bool local) =>
        at < now - KeepTime - (local ? BaseWindow + MaxRoundTrip : 0f);

    internal static bool ForgetRemote(float at, float now, bool done) =>
        at < now - KeepTime - (done ? 0f : 2 * (BaseWindow + MaxRoundTrip));

    internal static bool WindowKept(float at, float window, float now) => at - window >= now - KeepTime;

    /// <summary>
    /// An unpaired old attack can still compete with a newer one for the same local candidate.
    /// </summary>
    internal static bool CanPair(
        float time, float now, float window, List<(float From, float To)> gaps, float? incompleteFrom
    ) {
        if (Expired(time, now, local: false) || time >= incompleteFrom - window) return false;
        foreach (var (from, to) in gaps) {
            if (time >= from - window && time <= to + window) {
                return false;
            }
        }

        return true;
    }

    #endregion

    #region The log

    /// <summary>
    /// Writes down a thing that came up here and not in the game of a member: in full the first time in the visit.
    /// </summary>
    private void OnOnlyHere(ushort id, Partner partner, Appearance ours, float now) {
        if (Count(partner.OnlyHere, ours.Name) > 1) {
            return;
        }

        _builder.Clear();
        _builder.Append("[Attacks] Unmatched here in ").Append(_visitScene).Append(" against ").Append(NameOf(id))
            .Append(": ").Append(ours.Name)
            .AppendLine().Append("    came up at ").Append(Where(ours.Place)).Append(", ")
            .Append(Seconds(ours.Time - _visitStart)).Append(" into the visit")
            .AppendLine().Append("    ").Append(ours.Context);
        AppendNearest(
            partner.Theirs, ours.NameHash, ours.Time - partner.Offset - partner.Lag, ours.Place,
            $"in {NameOf(id)}'s game", since: now - KeepTime - partner.Offset
        );
        AppendRunner();
        Logger.Info(_builder.ToString());
    }

    /// <summary>
    /// Writes down a thing that came up in the game of a member and not here: in full the first time in the visit.
    /// </summary>
    private void OnOnlyThere(ushort id, Partner partner, TheirAppearance theirs, float at, float now) {
        var name = partner.Game.Names.TryGetValue(theirs.NameHash, out var text) ? text : $"#{theirs.NameHash:X8}";
        if (Count(partner.OnlyThere, name) > 1) {
            return;
        }

        _builder.Clear();
        _builder.Append("[Attacks] Unmatched in ").Append(NameOf(id)).Append("'s game in ").Append(_visitScene)
            .Append(": ").Append(name)
            .AppendLine().Append("    came up there at ").Append(Where(theirs.Place)).Append(", about ")
            .Append(Seconds(at - _visitStart)).Append(" into the visit by this game's clock");
        AppendNearest(_here, theirs.NameHash, at + partner.Lag, theirs.Place, "here", FirstHereFrom(now - KeepTime));
        AppendRunner();
        Logger.Info(_builder.ToString());
    }

    /// <summary>
    /// Writes down a thing that came up in both games far apart: in full the first time in the visit.
    /// </summary>
    private void OnMoved(
        ushort id,
        Partner partner,
        Appearance ours,
        TheirAppearance theirs,
        float distance,
        float apart
    ) {
        if (!partner.Moved.TryGetValue(ours.Name, out var moved)) {
            moved = new Moved();
            partner.Moved[ours.Name] = moved;
        }

        moved.Count++;
        moved.Farthest = Mathf.Max(moved.Farthest, distance);
        if (moved.Count > 1) {
            return;
        }

        _builder.Clear();
        _builder.Append("[Attacks] In another place in ").Append(_visitScene).Append(" than in ").Append(NameOf(id))
            .Append("'s game: ").Append(ours.Name)
            .AppendLine().Append("    here at ").Append(Where(ours.Place)).Append(", there at ")
            .Append(Where(theirs.Place)).Append(", ").Append(distance.ToString("0.0", CultureInfo.InvariantCulture))
            .Append(" apart; here ").Append(Milliseconds(apart))
            .Append(" after there by the clocks set side by side, the way of a word included, where ")
            .Append(Milliseconds(partner.Lag)).Append(" is usual")
            .AppendLine().Append("    ").Append(ours.Context);
        AppendRunner();
        Logger.Info(_builder.ToString());
    }

    /// <summary>
    /// Adds to a line of the log the thing counted under the same name on the other side that came up nearest to when
    /// it would have, which tells a thing that came up late from one that did not come up at all.
    /// </summary>
    private void AppendNearest<T>(
        List<T> list, uint nameHash, float time, Vector2 place, string where, int first = 0, float since = float.MinValue
    )
        where T : class, ISeen {
        T? nearest = null;
        for (var i = first; i < list.Count; i++) {
            var seen = list[i];
            if (seen.Time >= since && seen.NameHash == nameHash &&
                (nearest == null || System.Math.Abs(seen.Time - time) < System.Math.Abs(nearest.Time - time))) {
                nearest = seen;
            }
        }

        _builder.AppendLine().Append("    ");
        if (nearest == null) {
            _builder.Append("nothing under that name recorded ").Append(where).Append(" in the last ")
                .Append(Seconds(KeepTime));
            return;
        }

        _builder.Append("the nearest under that name ").Append(where).Append(" came up ")
            .Append(Milliseconds(nearest.Time - time)).Append(" from when it would have, ")
            .Append(Vector2.Distance(nearest.Place, place).ToString("0.0", CultureInfo.InvariantCulture))
            .Append(" away");
    }

    /// <summary>
    /// Adds to a line of the log whether this game runs the room.
    /// </summary>
    private void AppendRunner() {
        _builder.AppendLine().Append("    this game runs the room: ").Append(_entityManager.IsSceneHost ? "yes" : "no");
    }

    /// <summary>
    /// Counts a name in a tally and gives its count.
    /// </summary>
    private static int Count(Dictionary<string, int> tally, string name) {
        tally.TryGetValue(name, out var count);
        tally[name] = ++count;
        return count;
    }

    /// <summary>
    /// The name of a member for the log.
    /// </summary>
    private string NameOf(ushort id) {
        return _playerData.TryGetValue(id, out var member) ? member.Username : $"player {id}";
    }

    /// <summary>
    /// Stops watching the room, and writes down what the comparison with each member found while they were in it
    /// together.
    /// </summary>
    private void EndVisit() {
        if (_visitScene == null) {
            return;
        }

        var scene = _visitScene;
        var now = Time.unscaledTime;
        foreach (var pair in _otherScenes) {
            if (!_partners.ContainsKey(pair.Key)) {
                Logger.Info($"[Attacks] {NameOf(pair.Key)}'s game watched {pair.Value} while this one watched {scene}");
            }
        }

        foreach (var pair in _partners) {
            var partner = pair.Value;
            _builder.Clear();
            _builder.Append("[Attacks] Left ").Append(scene).Append(" after ").Append(Seconds(now - _visitStart))
                .Append(" with ").Append(NameOf(pair.Key)).Append(": ").Append(_visitCount).Append(" came up here, ")
                .Append(partner.Count).Append(" there, ").Append(partner.Matched).Append(" matched within the window; ")
                .Append(LagSummary(partner.Matched, partner.Lag));
            if (partner.Coverage.Dropped > 0 || _visitDropped > 0) {
                _builder.Append("; too many to send: ").Append(_visitDropped).Append(" here, ")
                    .Append(partner.Coverage.Dropped).Append(" there");
            }

            AppendTally("unmatched in this game", partner.OnlyHere);
            AppendTally($"unmatched in {NameOf(pair.Key)}'s game", partner.OnlyThere);
            if (partner.Moved.Count > 0) {
                _builder.AppendLine().Append("    in another place in each:");
                foreach (var moved in partner.Moved.OrderByDescending(moved => moved.Value.Count).Take(MaxListed)) {
                    _builder.AppendLine().Append("      ").Append(moved.Key).Append(" x").Append(moved.Value.Count)
                        .Append(", up to ")
                        .Append(moved.Value.Farthest.ToString("0.0", CultureInfo.InvariantCulture)).Append(" apart");
                }
            }

            Logger.Info(_builder.ToString());
        }

        if (_partners.Count == 0 && _otherScenes.Count == 0 && now - _visitStart >= 5f) {
            Logger.Info($"[Attacks] Nothing came from the members' games in {scene} for {Seconds(now - _visitStart)}");
        }

        _visitScene = null;
        _here.Clear();
        _unsent.Clear();
        _partners.Clear();
        _otherScenes.Clear();
        _namesSent.Clear();
    }

    internal static string LagSummary(int matched, float lag) => matched == 0
        ? "lag unknown (no matched pairs)"
        : $"things there usually came up here {Milliseconds(lag)} later by the clocks set side by side";

    /// <summary>
    /// Adds a tally of names to the line of the end of a visit, the most counted first.
    /// </summary>
    private void AppendTally(string what, Dictionary<string, int> tally) {
        if (tally.Count == 0) {
            return;
        }

        _builder.AppendLine().Append("    ").Append(what).Append(':');
        foreach (var pair in tally.OrderByDescending(pair => pair.Value).Take(MaxListed)) {
            _builder.AppendLine().Append("      ").Append(pair.Key).Append(" x").Append(pair.Value);
        }

        if (tally.Count > MaxListed) {
            _builder.AppendLine().Append("      and ").Append(tally.Count - MaxListed).Append(" more names");
        }
    }

    /// <summary>
    /// A number of seconds as text.
    /// </summary>
    private static string Seconds(float seconds) {
        return seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
    }

    /// <summary>
    /// A number of seconds as text in milliseconds, with its sign.
    /// </summary>
    private static string Milliseconds(float seconds) {
        return (seconds * 1000f).ToString("+0;-0;0", CultureInfo.InvariantCulture) + " ms";
    }

    /// <summary>
    /// A place in the room as text.
    /// </summary>
    private static string Where(Vector2 position) {
        return $"({position.x.ToString("0.0", CultureInfo.InvariantCulture)}, " +
               $"{position.y.ToString("0.0", CultureInfo.InvariantCulture)})";
    }

    #endregion

    /// <summary>
    /// The FNV-1a hash of a text, which is the same in every game, unlike the hash of a string in .NET.
    /// </summary>
    private static uint Hash(string text) => StableHash.Of(text);

    /// <summary>
    /// Whether a thing that can hurt was on at the last look, and when it last went off.
    /// </summary>
    private sealed class Watch {
        /// <summary>
        /// Whether it was on.
        /// </summary>
        public bool On;
        public DamageGate? Gate;

        /// <summary>
        /// When it last went off, or less than 0 if it did not since it was first seen.
        /// </summary>
        public float OffAt = -1f;

        /// <summary>
        /// Whether it is a part of something spawned or thrown, once that was found.
        /// </summary>
        public bool? Spawned;
    }

    /// <summary>
    /// A thing that came up in a game: its names, when and where.
    /// </summary>
    private interface ISeen {
        /// <summary>
        /// The hash of the name that tells it apart.
        /// </summary>
        uint PairHash { get; }

        /// <summary>
        /// The hash of the name it is counted under in the log.
        /// </summary>
        uint NameHash { get; }

        /// <summary>
        /// When it came up, by the clock of the game it came up in.
        /// </summary>
        float Time { get; }

        /// <summary>
        /// Where it came up.
        /// </summary>
        Vector2 Place { get; }
    }

    /// <summary>
    /// A thing that came up here.
    /// </summary>
    private sealed class Appearance(
        uint pairHash,
        string name,
        uint nameHash,
        float time,
        Vector2 place,
        string context
    ) : ISeen {
        /// <inheritdoc />
        public uint PairHash { get; } = pairHash;

        /// <summary>
        /// The name it is counted under in the log.
        /// </summary>
        public string Name { get; } = name;

        /// <inheritdoc />
        public uint NameHash { get; } = nameHash;

        /// <inheritdoc />
        public float Time { get; } = time;

        /// <inheritdoc />
        public Vector2 Place { get; } = place;

        /// <summary>
        /// What was said of it as it came up.
        /// </summary>
        public string Context { get; } = context;

        /// <summary>
        /// The members whose games it was compared with: paired with one of theirs or written down.
        /// </summary>
        private List<ushort>? _doneFor;

        /// <summary>
        /// Whether it was compared with the game of a member.
        /// </summary>
        public bool IsDoneFor(ushort id) {
            return _doneFor != null && _doneFor.Contains(id);
        }

        /// <summary>
        /// Marks it as compared with the game of a member.
        /// </summary>
        public void SetDoneFor(ushort id) {
            (_doneFor ??= []).Add(id);
        }
    }

    /// <summary>
    /// A thing that came up in the game of a member.
    /// </summary>
    private sealed class TheirAppearance(uint pairHash, uint nameHash, float time, Vector2 place, uint batch) : ISeen {
        public uint Batch { get; } = batch;

        /// <inheritdoc />
        public uint PairHash { get; } = pairHash;

        /// <inheritdoc />
        public uint NameHash { get; } = nameHash;

        /// <inheritdoc />
        public float Time { get; } = time;

        /// <inheritdoc />
        public Vector2 Place { get; } = place;

        /// <summary>
        /// Whether it was paired with one here or written down.
        /// </summary>
        public bool Done { get; set; }
    }

    /// <summary>
    /// How often a thing came up in another place in each game, and how far apart at most.
    /// </summary>
    private sealed class Moved {
        /// <summary>
        /// How often.
        /// </summary>
        public int Count;

        /// <summary>
        /// How far apart at most, in units of the room.
        /// </summary>
        public float Farthest;
    }

    internal sealed class MemberClock {
        private readonly Queue<float> _readings = new();
        public bool Ready => _readings.Count >= 2;
        public uint RunId { get; private set; }

        /// <summary>
        /// What the clock of this game is ahead of the member's by, as a word took the least time on the way.
        /// </summary>
        public float Offset { get; private set; }

        /// <summary>
        /// The time that words take from the member's game to the server and back, as its last word said, in ms.
        /// </summary>
        public int RoundTrip { get; private set; }

        public bool BeforeVisit(float time, float visitStart) => Ready && time + Offset < visitStart;

        public void Sample(uint run, float reading, int roundTrip) {
            if (RunId != run) {
                RunId = run;
                _readings.Clear();
            }
            RoundTrip = roundTrip;
            _readings.Enqueue(reading);
            if (_readings.Count > ClockReadings) {
                _readings.Dequeue();
            }
            Offset = _readings.Min();
        }
    }

    internal sealed class MemberGame {
        private const int Width = sizeof(ulong) * 8;
        private readonly HashSet<uint> _retiredRuns = [];
        private readonly (float Start, float? TruncatedEnd)[] _batches = new (float, float?)[Width];
        private uint _latest;
        private ulong _seen;

        public MemberClock Combat { get; } = new();
        public MemberClock Diagnostic { get; } = new();
        public Dictionary<uint, string> Names { get; } = new();

        public bool Take(uint run, uint seq, float start, float reading, int roundTrip, float? truncatedEnd = null) {
            Combat.Sample(run, reading, roundTrip);
            if (_seen != 0 && Diagnostic.RunId != run) {
                if (_retiredRuns.Contains(run)) {
                    return false;
                }
                _retiredRuns.Add(Diagnostic.RunId);
                Names.Clear();
                _seen = 0;
            }
            var advance = _seen == 0 ? Width : unchecked((int) (seq - _latest));
            if (advance > 0) {
                _seen = (advance < Width ? _seen << advance : 0) | 1;
                _latest = seq;
            } else {
                if (advance <= -Width || (_seen & (1UL << -advance)) != 0) {
                    return false;
                }
                _seen |= 1UL << -advance;
                roundTrip = Diagnostic.RoundTrip;
            }

            _batches[seq % Width] = (start, truncatedEnd);
            Diagnostic.Sample(run, reading, roundTrip);
            return true;
        }

        public bool MissingBefore(uint batch, float here, float window, float visitStart) {
            var current = batch;
            for (var age = unchecked(_latest - batch); age < Width; age++, batch--) {
                var history = _seen >> (int) age;
                if ((history & 1) == 0) {
                    return batch != 0 || history != 0;
                }
                var record = _batches[batch % Width];
                if (batch != current && record.TruncatedEnd is { } end) {
                    var until = end + Diagnostic.Offset;
                    return until >= visitStart && until + window >= here;
                }
                var start = record.Start + Diagnostic.Offset;
                if (start < visitStart || start + window < here) {
                    break;
                }
            }
            return false;
        }
    }

    internal sealed class BatchCoverage {
        private readonly List<(float From, float To)> _ranges = [];
        public int Dropped { get; private set; }

        public void Record(float start, float end, int dropped) {
            if (dropped > 0) {
                Dropped += dropped;
                return;
            }

            var i = _ranges.Count;
            while (i > 0 && _ranges[i - 1].To >= start) {
                var range = _ranges[--i];
                if (range.From > end) {
                    continue;
                }
                start = System.Math.Min(start, range.From);
                end = System.Math.Max(end, range.To);
                _ranges.RemoveAt(i);
            }
            _ranges.Insert(i, (start, end));
        }

        public bool Covers(float time, float window, float offset = 0f) {
            for (var i = _ranges.Count - 1; i >= 0; i--) {
                var (from, to) = _ranges[i];
                if (to + offset - window < time) {
                    break;
                }
                if (from + offset + window < time) {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// What the game of a member said came up in the room, and what the comparison with it found.
    /// </summary>
    private sealed class Partner(MemberGame game) {
        /// <summary>
        /// What is known of the member's game beyond the visit.
        /// </summary>
        public MemberGame Game { get; } = game;

        /// <summary>
        /// What the clock of this game is ahead of the member's by.
        /// </summary>
        public float Offset => Game.Diagnostic.Offset;

        public BatchCoverage Coverage { get; } = new();

        /// <summary>
        /// What came up in the member's game and is yet to be compared, or was compared a short while ago.
        /// </summary>
        public List<TheirAppearance> Theirs { get; } = [];

        /// <summary>
        /// How much later than in the member's game, by the clocks set side by side, the things of the last pairs
        /// came up here.
        /// </summary>
        private readonly Queue<float> _lags = new();

        /// <summary>
        /// How much later than in the member's game things usually come up here, by the clocks set side by side: the
        /// middle of the last pairs, or 0 before any.
        /// </summary>
        public float Lag { get; private set; }

        /// <summary>
        /// How many things came up in the member's game in the room, as its words carried them.
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// How many things came up in both games.
        /// </summary>
        public int Matched { get; set; }

        /// <summary>
        /// How often each name came up only here.
        /// </summary>
        public Dictionary<string, int> OnlyHere { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// How often each name came up only in the member's game.
        /// </summary>
        public Dictionary<string, int> OnlyThere { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// How often each name came up in another place in each game.
        /// </summary>
        public Dictionary<string, Moved> Moved { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Takes how much later a pair came up here than there into what is usual.
        /// </summary>
        public void NoteLag(float lag) {
            _lags.Enqueue(lag);
            if (_lags.Count > LagReadings) {
                _lags.Dequeue();
            }

            var sorted = _lags.OrderBy(value => value).ToList();
            Lag = sorted[sorted.Count / 2];
        }
    }
}
