using System;
using System.Threading.Tasks;

namespace Source1.Hl2;

/// <summary>
/// The HEV suit's voice, ported from CBasePlayer::SetSuitUpdate, CheckSuitUpdate and the damage report in OnTakeDamage_Alive.
/// A wearer hears queued reports (at most four, 3.5 seconds apart, a given report not repeating for its hold-off), the death
/// alarm when they die, and the logon sentence when they put the suit on. Reports are decided on the host and spoken on the
/// wearer's own client, in 2D.
/// </summary>
[Title( "HEV Suit" )]
[Category( "Half-Life 2" )]
public sealed class HevSuit : Component, Component.IDamageable.IEvents
{
	/// <summary>The mount the suit's sentences (scripts/sentences.txt) and vox waves come from.</summary>
	public const string MountName = "hl2";

	// player.h: SUIT_NEXT_IN_*, CSUITPLAYLIST, and CheckSuitUpdate's SUITUPDATETIME and SUITFIRSTUPDATETIME.
	const float In30Sec = 30, In1Min = 60, In5Min = 300, In10Min = 600, In30Min = 1800;
	const float UpdateInterval = 3.5f, FirstUpdateDelay = 0.1f;
	const int QueueSlots = 4;
	const float PauseScale = 1f;     // 1 = commas and periods last as long as their wave files, as in the engine; lower to tighten
	const float WordOverlap = 0.04f; // start the next word this many seconds before this one ends

	readonly List<(string Name, bool Group)> _queue = [];
	readonly Dictionary<string, float> _noRepeat = new( StringComparer.OrdinalIgnoreCase );
	float _nextUpdate; // 0 while the queue is idle, as m_flSuitUpdate
	float _lastHealth = -1;
	string _logon;
	float _logonAt;
	static readonly HashSet<string> _missing = [];

	/// <summary>Logs every hit the suit sees (its damage tags and health) and every report it queues, to find what a source tags its damage with.</summary>
	[Property] public bool Debug { get; set; }

	/// <summary>Whether this object wears the suit: it has the component.</summary>
	public static bool IsWorn( GameObject player ) => player.IsValid() && player.GetComponent<HevSuit>().IsValid();

	/// <summary>
	/// Host only: puts the suit on a player and plays the logon, the long one (HEV_AAx) or the short one (HEV_A0, item_suit's
	/// short logon spawnflag). False when they already wear it, as CItemSuit::MyTouch leaves it lying.
	/// </summary>
	public static bool Equip( GameObject player, bool shortLogon = false )
	{
		if ( !Networking.IsHost || !player.IsValid() || IsWorn( player ) ) return false;
		var suit = player.AddComponent<HevSuit>();
		player.Network.Refresh( suit );
		// The component has to reach its owner before it can be sent a sentence.
		suit._logon = shortLogon ? "HEV_A0" : "HEV_AAx";
		suit._logonAt = Time.Now + 0.25f;
		return true;
	}

	/// <summary>
	/// Host only: queues a sentence (a name such as HEV_DMG4) or one of a group's alternatives (HEV_DEAD). It is dropped when it
	/// was queued within <paramref name="noRepeat"/> seconds already, and the oldest queued report goes when four wait.
	/// </summary>
	public void Report( string sentence, float noRepeat = 0, bool group = false )
	{
		if ( !Networking.IsHost ) return;
		var key = (group ? "group:" : "") + sentence;
		if ( Debug ) Log.Info( $"[HEV] report {sentence}{(_noRepeat.TryGetValue( key, out var held ) && held > Time.Now ? " (held off)" : "")}" );
		if ( _noRepeat.TryGetValue( key, out var until ) && until > Time.Now ) return;
		if ( noRepeat > 0 ) _noRepeat[key] = Time.Now + noRepeat;

		if ( _queue.Count >= QueueSlots ) _queue.RemoveAt( 0 );
		_queue.Add( (sentence, group) );
		if ( _nextUpdate <= Time.Now )
			_nextUpdate = Time.Now + (_nextUpdate == 0 ? FirstUpdateDelay : UpdateInterval);
	}

	/// <summary>The suit must never break the player: anything it throws is logged, with its stack, and swallowed.</summary>
	static void Fail( string where, Exception e ) => Log.Warning( $"[HEV] {where} failed: {e}" );

	protected override void OnFixedUpdate()
	{
		try { FixedTick(); }
		catch ( Exception e ) { Fail( "OnFixedUpdate", e ); }
	}

	void FixedTick()
	{
		if ( !Networking.IsHost ) return;

		WatchAmmo();

		// The health before a hit, kept here so a hit that sends no OnDamaging still has one.
		if ( Npcs.HealthOf( GameObject ) is { } current && current.Health > 0 )
		{
			// A drop no damage event reported (the sandbox's player may not send one, or a source sets health itself) is still
			// diagnosed, by its size alone: the reports that go by tags stay quiet, those that go by health still speak.
			if ( _lastHealth >= 0 && current.Health < _lastHealth - 0.01f )
			{
				if ( Debug ) Log.Info( $"[HEV] health fell {_lastHealth} -> {current.Health} with no damage event" );
				DiagnoseDamage( new TagSet(), _lastHealth, current.Health, _lastHealth - current.Health );
			}
			_lastHealth = current.Health;
		}

		if ( _logon is not null && Time.Now >= _logonAt )
		{
			Speak( _logon, false );
			_logon = null;
		}

		if ( _nextUpdate <= 0 || Time.Now < _nextUpdate ) return;
		if ( _queue.Count == 0 )
		{
			_nextUpdate = 0;
			return;
		}

		var (name, group) = _queue[0];
		_queue.RemoveAt( 0 );
		Speak( name, group );
		_nextUpdate = Time.Now + UpdateInterval;
	}

	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent hit )
	{
		try
		{
			if ( Networking.IsHost && hit.Victim == GameObject && Npcs.HealthOf( GameObject ) is { } health )
				_lastHealth = health.Health;
		}
		catch ( Exception e ) { Fail( "OnDamaging", e ); }
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		try { HandleDamaged( hit ); }
		catch ( Exception e ) { Fail( "OnDamaged", e ); }
	}

	void HandleDamaged( IDamageable.DamageEvent hit )
	{
		if ( !Networking.IsHost || hit.Victim != GameObject || Npcs.HealthOf( GameObject ) is not { } health ) return;

		var before = _lastHealth;
		_lastHealth = health.Health;
		var attacker = hit.DamageInfo.Attacker?.Name ?? "";
		if ( Debug ) Log.Info( $"[HEV] hit: tags=[{string.Join( ", ", hit.DamageInfo.Tags )}] attacker={attacker} health {before} -> {health.Health}" );
		if ( health.Health <= 0 || before < 0 ) return; // the death alarm takes over

		var lost = before - health.Health;
		if ( lost <= 0 ) return;
		DiagnoseDamage( hit.DamageInfo.Tags, before, health.Health, lost, attacker );
	}

	/// <summary>
	/// Host only: poison that bypasses the damage events (the poison headcrab's bite sets the health itself). The suit reports
	/// blood toxins and, as for any time-based damage, warns of its continuing effects.
	/// </summary>
	public void Poisoned( float healthBefore )
	{
		if ( Debug ) Log.Info( $"[HEV] poisoned, health was {healthBefore}" );
		_lastHealth = -1; // the bite sets the health itself, so the next tick starts over from it
		Report( "HEV_DMG3", In1Min ); // blood toxins detected
		Automedic();
		WarnOfContinuingDamage( healthBefore );
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		try
		{
			if ( !Networking.IsHost || death.Victim != GameObject ) return;
			// SetSuitUpdate( NULL ) empties the queue, then a death alarm plays at once.
			_queue.Clear();
			_nextUpdate = 0;
			Speak( "HEV_DEAD", true );
		}
		catch ( Exception e ) { Fail( "OnDied", e ); }
	}

	/// <summary>The suit's diagnosis of a hit, as CBasePlayer::OnTakeDamage_Alive speaks it.</summary>
	void DiagnoseDamage( TagSet tags, float healthBefore, float health, float lastDamage, string attacker = "" )
	{
		// Damage types the sandbox names by tag. "melee" stands for DMG_CLUB; adjust here if a game tags its damage otherwise.
		bool Has( string tag ) => tags.Has( tag );
		// The sandbox tags every melee hit "melee", whether a crowbar or a claw. DMG_CLUB and DMG_SLASH differ in the original
		// (fractures versus lacerations), so a hit dealt by a clawed attacker (zombie, antlion, barnacle...) counts as a slash.
		// Over 25 damage in one hit it is a major laceration (HEV_DMG1), below that a minor one (HEV_DMG0), as in the original.
		var slash = SlashTags.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ).Any( Has )
			|| (!Has( DamageTags.Bullet ) && SlashAttackers.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries )
				.Any( a => attacker.Contains( a, StringComparison.OrdinalIgnoreCase ) ));
		bool timeBased = Has( "poison" ) || Has( "paralyze" ) || Has( "nervegas" ) || Has( "radiation" ) || Has( "acid" );

		var trivial = health > 75 || lastDamage < 5;
		var major = lastDamage > 25;
		var critical = health < 30;

		if ( !trivial || timeBased )
		{
			if ( Has( DamageTags.Melee ) && !slash )
			{
				if ( major ) Report( "HEV_DMG4", In30Sec ); // minor fracture
			}

			if ( Has( "fall" ) || Has( DamageTags.Crush ) )
				Report( major ? "HEV_DMG5" : "HEV_DMG4", In30Sec ); // major / minor fracture

			if ( Has( DamageTags.Bullet ) && lastDamage > 5 )
				Report( "HEV_DMG6", In30Sec ); // blood loss detected

			if ( slash )
				Report( major ? "HEV_DMG1" : "HEV_DMG0", In30Sec ); // major / minor laceration

			if ( Has( "sonic" ) && major )
				Report( "HEV_DMG2", In1Min ); // internal bleeding

			if ( Has( "poison" ) || Has( "paralyze" ) )
			{
				Report( "HEV_DMG3", In1Min ); // blood toxins detected
				Automedic();
			}

			if ( Has( "acid" ) )
				Report( "HEV_DET1", In1Min ); // hazardous chemicals detected

			if ( Has( "nervegas" ) )
				Report( "HEV_DET0", In1Min ); // biohazard detected

			if ( Has( "radiation" ) )
				Report( "HEV_DET2", In1Min ); // radiation detected
		}

		// First major damage: the automedic comes on and gives a morphine shot.
		if ( !trivial && major && healthBefore >= 75 )
		{
			Report( "HEV_MED1", In30Min ); // automedic on
			Report( "HEV_HEAL7", In30Min ); // morphine shot
		}

		// Already hurt, now critical.
		if ( !trivial && critical && healthBefore < 75 )
		{
			if ( health < 6 ) Report( "HEV_HLTH3", In10Min ); // near death
			else if ( health < 20 ) Report( "HEV_HLTH2", In10Min ); // health critical

			if ( Game.Random.Int( 0, 3 ) == 0 && healthBefore < 50 )
				Report( "HEV_DMG7", In5Min ); // seek medical attention
		}

		if ( timeBased ) WarnOfContinuingDamage( healthBefore );
	}

	/// <summary>Time-based damage warns of its continuing effects once the wearer is hurt.</summary>
	void WarnOfContinuingDamage( float healthBefore )
	{
		if ( healthBefore >= 75 ) return;
		if ( healthBefore < 50 )
		{
			if ( Game.Random.Int( 0, 3 ) == 0 ) Report( "HEV_DMG7", In5Min ); // seek medical attention
		}
		else
			Report( "HEV_HLTH1", In10Min ); // health dropping
	}

	readonly Dictionary<BaseCombatWeapon, int> _ammoSeen = new();

	/// <summary>
	/// Host only: the suit says "ammunition depleted" when a held weapon's primary ammo (clip + reserve) falls to zero.
	/// Reloading only moves ammo from the reserve to the clip, so it never trips this; only shooting does.
	/// </summary>
	void WatchAmmo()
	{
		var depleted = false;

		foreach ( var weapon in Scene.GetAllComponents<BaseCombatWeapon>() )
		{
			if ( !weapon.IsValid() || weapon.Holder?.GameObject != GameObject ) continue;
			if ( !weapon.UsesAmmo || weapon.PrimaryAmmoType is null ) continue; // no ammo type: a bottomless reserve

			var total = weapon.Ammo1 + (weapon.UsesPrimaryClip ? Math.Max( 0, weapon.Clip1 ) : 0);
			if ( _ammoSeen.TryGetValue( weapon, out var before ) && before > 0 && total <= 0 )
			{
				if ( Debug ) Log.Info( $"[HEV] {weapon.GameObject.Name} is out of ammo" );
				depleted = true;
			}
			_ammoSeen[weapon] = total;
		}

		// Weapons that share an ammo type run dry together; the suit speaks once.
		if ( depleted ) Report( "HEV_AMO0" ); // ammunition depleted, no hold-off

		foreach ( var gone in _ammoSeen.Keys.Where( x => !x.IsValid() ).ToList() )
			_ammoSeen.Remove( gone );
	}

	/// <summary>Console variable hev_volume: scales everything the suit plays (sentence words and quick info beeps). Saved between sessions.</summary>
	[ConVar( "suitvolume", ConVarFlags.Saved )]
	public static float SoundVolume { get; set; } = 1f;

	/// <summary>
	/// Makes a suit sound the wearer's own: 2D (no panning or distance), no Doppler, and it follows the wearer, so it never
	/// stays behind where it started while they move. Effects that depend on the sound's position, such as reverb in a tunnel,
	/// then follow the wearer too. A wearer who is gone (the death alarm) leaves the sound where it is.
	/// </summary>
	static void Attach( SoundHandle handle, GameObject wearer )
	{
		handle.SpacialBlend = 0;
		handle.DopplerScale = 0;

		if ( wearer.IsValid() )
		{
			handle.Parent = wearer;
			handle.FollowParent = true;
		}
	}

	// ---- quick info sounds (port of the warnings in CHUDQuickInfo::Paint) -----------------------------------

	/// <summary>Wave for HUDQuickInfo.LowHealth, under the mount's sound folder.</summary>
	[Property] public string LowHealthSound { get; set; } = "common/warning.wav";

	/// <summary>Wave for HUDQuickInfo.LowAmmo, under the mount's sound folder.</summary>
	[Property] public string LowAmmoSound { get; set; } = "common/warning.wav";

	/// <summary>
	/// Comma separated damage tags that count as a slash (lacerations). Turn on Debug, get clawed by a zombie or antlion below
	/// 75 health, and add the tag the log shows for the hit.
	/// </summary>
	[Property] public string SlashTags { get; set; } = "slash";

	/// <summary>
	/// Comma separated name fragments of attackers whose hits are slashes (claws, bites, a barnacle's tongue), whatever the
	/// damage is tagged, except gunfire. Matched against the attacker's GameObject name, ignoring case. Turn on Debug: the log
	/// prints attacker=... for every hit, to check the names. A component already saved in a scene keeps its old value.
	/// </summary>
	[Property] public string SlashAttackers { get; set; } = "zombie, antlion, headcrab, barnacle";

	const int HealthWarningThreshold = 25;     // HEALTH_WARNING_THRESHOLD
	const float ClipPercThreshold = 0.75f;     // CLIP_PERC_THRESHOLD is defined outside hud_quickinfo.cpp; 0.75 is from memory

	int _quickHealth = 100; // m_lastHealth
	int _quickAmmo;         // m_lastAmmo, shared by every weapon like the HUD's
	bool _warnHealth, _warnAmmo;

	protected override void OnUpdate()
	{
		if ( IsProxy || Application.IsHeadless ) return; // the wearer's own client only
		try { QuickInfo(); }
		catch ( Exception e ) { Fail( "OnUpdate", e ); }
	}

	/// <summary>Plays the low health and low ammo beeps. Checked when the value changes, warning once until it recovers.</summary>
	void QuickInfo()
	{
		var weapon = Scene.GetAllComponents<BaseCombatWeapon>().FirstOrDefault( w => w.IsActive && w.Holder?.GameObject == GameObject );
		if ( weapon is null ) return; // the original checks nothing without an active weapon

		if ( Npcs.HealthOf( GameObject ) is { } vitals && vitals.Health > 0 )
		{
			var health = (int)vitals.Health;
			if ( health != _quickHealth )
			{
				_quickHealth = health;
				if ( health <= HealthWarningThreshold )
				{
					if ( !_warnHealth )
					{
						_warnHealth = true;
						_ = PlayLocal( GameObject, LowHealthSound );
					}
				}
				else _warnHealth = false;
			}
		}

		var ammo = weapon.Clip1;
		if ( ammo != _quickAmmo )
		{
			_quickAmmo = ammo;

			// Warn when the clip is down to a quarter, for weapons with a clip of more than one round.
			var clipSize = weapon.PrimaryClipSize;
			if ( clipSize > 1 && (float)ammo / clipSize <= 1f - ClipPercThreshold )
			{
				if ( !_warnAmmo )
				{
					_warnAmmo = true;
					_ = PlayLocal( GameObject, LowAmmoSound );
				}
			}
			else _warnAmmo = false;
		}
	}

	/// <summary>Plays a mounted wave once, in 2D, as EmitSound with a local player filter does.</summary>
	static async Task PlayLocal( GameObject wearer, string wave )
	{
		if ( string.IsNullOrEmpty( wave ) ) return;

		try
		{
			// Mounted sounds are named with their .wav ending, then .vsnd, as the sentence words are.
			var file = SoundFile.Load( $"mount://{MountName}/sound/{wave}.vsnd" );
			if ( !file.IsValid() ) return;
			if ( !file.IsLoaded && !await file.LoadAsync() ) return;

			var handle = Sound.PlayFile( file, SoundVolume, 1f );
			if ( !handle.IsValid() ) return;
			Attach( handle, wearer );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[HEV] could not play {wave}: {e.Message}" );
		}
	}

	/// <summary>The automedic comes on and gives a morphine shot, as after a major hit.</summary>
	void Automedic()
	{
		Report( "HEV_MED1", In30Min ); // automatic medical systems engaged
		Report( "HEV_HEAL7", In30Min ); // morphine administered
	}

	void Speak( string sentence, bool group ) => Play( sentence, group, Game.Random.Int( 0, int.MaxValue - 1 ) );

	[Rpc.Owner( NetFlags.HostOnly | NetFlags.Reliable )]
	void Play( string sentence, bool group, int seed )
	{
		if ( Application.IsHeadless ) return;
		_ = PlayAsync( GameObject, sentence, group, seed );
	}

	/// <summary>
	/// Speaks a sentence's words back to back, in 2D. Sentences are not queued behind each other: as in the original, only their
	/// start times are spaced (UpdateInterval), so a long sentence overlaps the next one and the death alarm plays over the rest.
	/// </summary>
	// Static, and not tied to the component: the death alarm has to finish after the player is gone.
	static async Task PlayAsync( GameObject wearer, string sentence, bool group, int seed )
	{
		try
		{
			await PlayCore( wearer, sentence, group, seed );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[HEV] could not speak {sentence}: {e.Message}" );
		}
	}

	static async Task PlayCore( GameObject wearer, string sentence, bool group, int seed )
	{
		var words = Resolve( sentence, group, seed );
		if ( words is null ) return;

		// Load every wave first, so a file load never lands between two words.
		var parts = new List<(SoundFile File, float Pitch, float Volume, bool Pause)>();
		foreach ( var word in words )
		{
			if ( word.Waves.Length == 0 ) continue;
			var wave = word.Waves[seed % word.Waves.Length];
			var file = SoundFile.Load( $"mount://{MountName}/{wave}.vsnd" );
			if ( !file.IsValid() ) continue;
			// Load returns before the sound has data; Duration is not readable until it has loaded.
			if ( !file.IsLoaded && !await file.LoadAsync() ) continue;
			parts.Add( (file, word.Pitch, word.Volume, wave.EndsWith( "_comma.wav" ) || wave.EndsWith( "_period.wav" )) );
		}

		foreach ( var (file, pitch, volume, pause) in parts )
		{
			if ( !Game.IsPlaying ) return;
			var length = file.Duration / MathF.Max( pitch, 0.01f ); // a higher pitch plays faster

			if ( pause )
			{
				await GameTask.Delay( (int)(length * PauseScale * 1100) );
				continue;
			}

			var handle = Sound.PlayFile( file, volume * SoundVolume, pitch );
			if ( !handle.IsValid() ) continue;
			Attach( handle, wearer ); // checked per word, so the death alarm survives the wearer being removed

			// Hand over just before the word ends instead of waiting for the mixer to report it stopped.
			// A word that never reports playing must not hold the sentence up, so the wait has a limit.
			var limit = RealTime.Now + length + 1f;
			while ( handle.IsValid() && handle.IsPlaying && handle.Time < length - WordOverlap && RealTime.Now < limit && Game.IsPlaying )
				await GameTask.Delay( 1 );
		}
	}

	/// <summary>The words of a sentence by its name (HEV_DMG4), or one of a group's alternatives picked by the seed (HEV_DEAD).</summary>
	static SentenceWord[] Resolve( string sentence, bool group, int seed )
	{
		var key = sentence.TrimStart( '!' ).ToUpperInvariant();
		if ( !Speech.Sentences( MountName ).TryGetValue( key, out var alternatives ) || alternatives.Count == 0 )
		{
			// A numbered sentence such as HEV_DMG3 is only found by name once SourceSentences.cs has the patch that adds those names.
			if ( _missing.Add( key ) ) Log.Warning( $"[HEV] no sentence named {key} in the {MountName} sentences, so it is not spoken (is the SourceSentences.cs patch applied?)" );
			return null;
		}
		return group ? alternatives[seed % alternatives.Count] : alternatives[0];
	}
}
