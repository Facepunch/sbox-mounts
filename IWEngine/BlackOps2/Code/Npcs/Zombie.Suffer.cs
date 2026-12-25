namespace BlackOps2;

/// <summary>What a special weapon leaves of someone.</summary>
enum Doom { None, Vanish, Frozen, Burnt, Shocked, Blown }

public enum ZombieLook { Plain, Frozen, Burnt }

// What the special weapons do to those they hit
public sealed partial class Zombie
{
	/// <summary>Marks damage that goes on and on, which only pays for the kill.</summary>
	internal const string QuietTag = "bo2_quiet";
	/// <summary>The most that one hit takes off those with a health of their own.</summary>
	const float BossDamage = 500;
	/// <summary>How fast those who got slowed down speed up again, per second.</summary>
	const float Recovery = 0.8f;
	const float LeastFrozen = 1.8f, MostFrozen = 2.3f;
	const string Flames = "env/fire/fx_fire_zombie_torso", FlamesSmall = "env/fire/fx_fire_zombie_md", IceBurst = "weapon/zmb_staff/fx_zmb_staff_ice_exp",
		Goo = "weapon/liquifier/fx_liquifier_goo_sizzle", GooBurst = "weapon/liquifier/fx_liquifier_goo_explo", ShockTorso = "weapon/zmb_staff/fx_zmb_staff_elec_ug_impact_hit_torso", ShockEyes = "maps/zombie/fx_zombie_tesla_shock_eyes";

	/// <summary>How it takes the things that only special weapons do.</summary>
	[Property] public List<ZombieClip> Reactions { get; set; } = [];

	/// <summary>How fast it goes, compared to normal.</summary>
	[Sync( SyncFlags.FromHost )] float Pace { get; set; } = 1;
	ZombieLook Look { get => (ZombieLook)SentLook; set => SentLook = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentLook { get; set; }

	Doom _doom;
	ZombieClip _reaction, _slide;
	TimeUntil _reacted, _slid, _slowed, _burned, _nextBurn, _dragged, _slips;
	float _burnDamage, _dragSpeed, _zap = 1;
	Vector3 _dragTo;
	bool _slipping;
	int _slipDepth;
	GameObject _culprit, _tool;
	float _blend;

	/// <summary>Whether a special weapon can do anything to it now.</summary>
	internal bool CanSuffer => this.IsValid() && _ready && !IsDying && !IsRising;
	internal Vector3 Middle => WorldPosition + Vector3.Up * (IsCrawling ? 14 : 42);
	/// <summary>A dart is stuck in it.</summary>
	internal bool IsDarted { get; set; }
	float Stride => (_gait?.Speed ?? 100) * MathF.Max( Pace, 0.05f );
	static bool Repeats( ZombieClip clip ) => clip.Name.Contains( "slipslide" ) || clip.Name.Contains( "acid_stun" );

	ZombieClip Reaction( string start ) => Reactions.Where( x => x.Name.Contains( start ) ).ToArray() is { Length: > 0 } found ? Game.Random.FromArray( found ) : null;

	/// <summary>Get hurt by a special weapon, on the host.</summary>
	internal void Harm( float amount, GameObject attacker, GameObject weapon, Vector3 origin, Doom doom = Doom.None, float push = 0, params string[] tags )
	{
		if ( !CanSuffer ) return;
		if ( !IsOrdinary ) amount = MathF.Min( amount, BossDamage );
		_doom = doom;
		var damage = new DamageInfo { Damage = amount, Attacker = attacker, Weapon = weapon, Origin = origin, Position = Middle, Impulse = ((Middle - origin).Normal + Vector3.Up * 0.35f) * push };
		foreach ( var tag in tags ) damage.Tags.Add( tag );
		((IDamageable)this).OnDamage( damage );
		if ( this.IsValid() && !IsDying ) _doom = Doom.None;
	}

	/// <summary>Kill it, however strong it is by now. Only those with a health of their own can take more than one.</summary>
	internal void Slay( GameObject attacker, GameObject weapon, Vector3 origin, Doom doom, float push = 0, params string[] tags ) =>
		Harm( IsOrdinary ? Health + 666 : BossDamage, attacker, weapon, origin, doom, push, tags );

	/// <summary>Go slower for a while.</summary>
	internal void Slow( float pace, float time )
	{
		Pace = MathF.Min( Pace, pace );
		_slowed = MathF.Max( _slowed, time );
	}

	/// <summary>Reel on the spot.</summary>
	internal void React( string start, float time )
	{
		if ( IsCrawling || IsAtWindow || _crosses || Reaction( start ) is not { } clip )
		{
			Stun( time );
			return;
		}
		_attack = null;
		(_reaction, _reacted) = (clip, time);
		Clip = clip.Name;
	}

	/// <summary>Keep burning for some time.</summary>
	internal void Burn( float perSecond, float time, GameObject attacker, GameObject weapon )
	{
		if ( !CanSuffer ) return;
		if ( _burned ) Blaze( time );
		_burnDamage = _burned ? perSecond : MathF.Max( _burnDamage, perSecond );
		_burned = time;
		(_culprit, _tool) = (attacker, weapon);
		if ( _nextBurn ) _nextBurn = 1;
	}

	/// <summary>Get hurt by cold, and turn to ice if that's too much.</summary>
	internal void Freeze( float damage, GameObject attacker, GameObject weapon, Vector3 origin, params string[] tags )
	{
		if ( !CanSuffer ) return;
		if ( IsOrdinary )
		{
			Slow( 0.3f, 2 );
			Look = ZombieLook.Frozen;
		}
		Harm( damage, attacker, weapon, origin, Doom.Frozen, 0, tags );
	}

	/// <summary>Be pulled somewhere.</summary>
	internal void Drag( Vector3 to, float speed )
	{
		if ( !IsOrdinary ) return;
		(_dragTo, _dragSpeed, _dragged) = (to, speed, 0.25f);
	}

	/// <summary>The Paralyzer slows down more and more, and hurts more and more.</summary>
	/// <returns>How much harder it hits by now.</returns>
	internal float Paralyze()
	{
		if ( !IsOrdinary ) return 1;
		Slow( Pace > 0.8f ? 0.8f : Pace > 0.6f ? 0.6f : Pace > 0.4f ? 0.4f : Pace > 0.2f ? 0.2f : 0.05f, 0.5f );
		return _zap = MathF.Min( _zap * 1.15f, 50 );
	}

	/// <summary>Skate over something slippery.</summary>
	internal void Slide( float time )
	{
		if ( IsCrawling || !CanSuffer ) return;
		_slide ??= Reaction( _gait?.Name.Contains( "walk" ) == true ? "walk_slipslide" : "run_slipslide" );
		_slid = time;
	}

	const float SlipReach = 120;
	const int MostSlips = 16;

	/// <summary>Get covered in goo, and burst a moment later with everyone near.</summary>
	internal void Slip( int depth, GameObject attacker, GameObject weapon )
	{
		if ( _slipping || !CanSuffer ) return;
		_slipping = true;
		(_slipDepth, _culprit, _tool) = (depth, attacker, weapon);
		_slips = Game.Random.Float( 0.75f, 1.5f );
		Flare( Goo, "j_head", _slips );
		Flare( Goo, "j_spinelower", _slips );
		Sound( "wpn_slipgun_zombie_impact" );
	}

	/// <summary>Whether it's busy with what was done to it, on the host.</summary>
	bool Suffers()
	{
		if ( Pace <= 0.06f )
		{
			Movement.Stop();
			return true;
		}
		if ( _reaction is not null )
		{
			Movement.Stop();
			if ( !_reacted ) return true;
			_reaction = null;
		}
		if ( _dragged ) return false;
		_attack = null;
		if ( ActiveSchedule is not null ) EndCurrentSchedule();
		Movement.MoveTo( Movement.ProjectPoint( _dragTo ) ?? _dragTo, 20, MathF.Max( _dragSpeed, Stride ) );
		return true;
	}

	/// <summary>Everything that goes on after a hit, on the host.</summary>
	void TendWounds()
	{
		if ( Dying || !_ready ) return;
		if ( _slowed && Pace < 1 )
		{
			Pace = MathF.Min( 1, Pace + Recovery * Time.Delta );
			if ( Pace >= 1 && Look == ZombieLook.Frozen ) Look = ZombieLook.Plain;
		}
		if ( _slowed && Pace >= 1 ) _zap = 1;
		if ( Movement.IsValid() ) Movement.WalkSpeed = Movement.RunSpeed = !_dragged ? MathF.Max( _dragSpeed, Stride ) : Stride;
		if ( !_burned && _nextBurn )
		{
			_nextBurn = 1;
			Harm( _burnDamage, Alive( _culprit ), Alive( _tool ), Middle, Doom.Burnt, 0, QuietTag );
		}
		if ( !_slipping || !_slips || !CanSuffer ) return;
		_slipping = false;
		Flare( GooBurst, "j_spinelower", 0 );
		Sound( "wpn_slipgun_zombie_explode" );
		if ( _slipDepth < MostSlips )
			foreach ( var other in Specials.Near( Scene, Middle, SlipReach ) )
				if ( other != this ) other.Slip( _slipDepth + 1, Alive( _culprit ), Alive( _tool ) );
		Slay( Alive( _culprit ), Alive( _tool ), Middle, Doom.Vanish );
	}

	static GameObject Alive( GameObject thing ) => thing.IsValid() ? thing : null;

	/// <summary>The animation for how it dies, or null when any will do.</summary>
	ZombieClip DoomClip() => _doom switch
	{
		Doom.Frozen => Reaction( IsCrawling ? "crawl_freeze_death" : "dlc4_freeze_death" ),
		Doom.Shocked => Reaction( IsCrawling ? "tesla_crawl_death" : "dlc4_tesla_death" ),
		Doom.Burnt when !IsCrawling => Reaction( "firestaff_death_walking" ),
		_ => null
	};

	/// <summary>What everyone sees of how it dies, on the host.</summary>
	void ShowDoom()
	{
		switch ( _doom )
		{
			case Doom.Frozen:
				Look = ZombieLook.Frozen;
				Sound( "wpn_waterstaff_freeze_zombie" );
				break;
			case Doom.Burnt:
				Look = ZombieLook.Burnt;
				Blaze( 5 );
				break;
			case Doom.Shocked:
				Flare( ShockTorso, "j_spineupper", 1.5f );
				Flare( ShockEyes, "j_eyeball_le", 2 );
				Sound( "wpn_imp_lightningstaff" );
				break;
		}
	}

	float DoomTime( ZombieClip clip ) => _doom == Doom.Frozen ? Game.Random.Float( LeastFrozen, MostFrozen ) : clip.LimpAt;

	void Shatter()
	{
		if ( _doom != Doom.Frozen ) return;
		Flare( IceBurst, "j_spine4", 0 );
		Sound( "wpn_waterstaff_shatter_zombie" );
	}

	bool LeavesNothing => _doom is Doom.Vanish or Doom.Frozen;

	/// <summary>Show an effect on a part of the body.</summary>
	/// <param name="time">How long to keep it there, or 0 to leave it where it starts.</param>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Flare( string effect, string bone, float time )
	{
		if ( Application.IsDedicatedServer || PlaceOf( bone ) is not { } start ) return;
		if ( time <= 0 )
		{
			EffectSystem.Play( Scene, effect, start );
			return;
		}
		TimeSince since = 0;
		EffectSystem.PlayOn( Scene, effect, () => since < time ? PlaceOf( bone ) : null );
	}

	Transform? PlaceOf( string bone ) => Figure is { IsValid: true } body ? body.TryGetBoneTransform( bone, out var place ) ? place : new Transform( body.WorldPosition + Vector3.Up * 40 ) : null;

	internal void Sound( string name )
	{
		if ( this.IsValid() ) SoundAt( name, WorldPosition + Vector3.Up * 40 );
	}

	/// <summary>Not said by the zombie itself, as it can be gone by then.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void SoundAt( string name, Vector3 place ) => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( name, place );

	SoundHandle _crackle;

	/// <summary>Flames on the whole body.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Blaze( float time )
	{
		if ( Application.IsDedicatedServer ) return;
		TimeSince since = 0;
		// These burn straight up, whichever way the body turns
		Transform? On( string bone ) => since < time && PlaceOf( bone ) is { } place ? place.WithRotation( Rotation.LookAt( Vector3.Up ) ) : null;
		EffectSystem.PlayOn( Scene, Flames, () => On( "j_spinelower" ) );
		foreach ( var bone in new[] { "j_head", "j_elbow_le", "j_elbow_ri", "j_knee_le", "j_knee_ri" } ) EffectSystem.PlayOn( Scene, FlamesSmall, () => On( bone ) );
		_crackle?.Stop();
		_crackle = Play( "zmb_fire_loop", Vector3.Up * 40 );
		_ = Quench( _crackle, time );
	}

	static async Task Quench( SoundHandle sound, float time )
	{
		await GameTask.DelaySeconds( time );
		sound?.Stop( 0.5f );
	}

	/// <summary>Ice and soot come over it bit by bit.</summary>
	void Tinge()
	{
		if ( Look == ZombieLook.Plain && _blend <= 0 || !Renderer.IsValid() ) return;
		_blend = Math.Clamp( _blend + (Look == ZombieLook.Plain ? -1 : 1) * Time.Delta * 1.5f, 0, 1 );
		if ( Look != ZombieLook.Plain ) _tinge = Look == ZombieLook.Frozen ? new Color( 0.45f, 0.75f, 1 ) : new Color( 0.1f, 0.08f, 0.07f );
		var tint = Color.Lerp( Color.White, _tinge, _blend );
		Renderer.Tint = tint;
		if ( Head.IsValid() ) Head.Tint = tint;
	}

	Color _tinge = Color.White;
}
