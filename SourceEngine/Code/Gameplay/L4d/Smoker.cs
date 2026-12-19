using System;
using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>
/// The Smoker as L4D2's bot plays it: it closes in until a survivor is in view within its tongue's reach, warns,
/// aims and lashes its tongue out, then reels the survivor in and chokes them until it is shoved, hurt enough or dies.
/// Up close it claws. Dying, it bursts into a cloud of smoke. The tongue is <see cref="SmokerTongue"/>.
/// </summary>
[Title( "L4D Smoker" )]
[Category( "Left 4 Dead" )]
public sealed class Smoker : SpecialInfected
{
	private protected override void Swung() => GetComponent<SmokerTongue>()?.Swing();

	/// <summary>A shove makes it let go of its victim, and staggers it.</summary>
	private protected override bool Shoved( Vector3 away, bool forward )
	{
		GetComponent<SmokerTongue>()?.Release();
		return false;
	}
}

/// <summary>
/// The Smoker bot's tongue, as L4D2's SmokerAttack, SmokerTongueVictim and CTongue run it, with the defaults read from its
/// server.dll:
/// <list type="bullet">
/// <item>with its tongue ready and a survivor in view within tongue_range (750) of its mouth it stops, plays
/// SmokerZombie.Warn and aims for smoker_tongue_delay (1.5 s on Normal; Easy doubles it, Hard and Expert skip it), then fires;</item>
/// <item>the tip flies at tongue_fly_speed (1000) toward the survivor's chest. It misses when it has flown 750, strikes the
/// world, or loses sight of them for over tongue_los_forgiveness_time (1 s); a missed tongue lies for
/// tongue_dropping_to_ground_time (2 s) before it is reeled back, and the next waits tongue_miss_delay (15 s);</item>
/// <item>a hit holds the survivor helpless. After tongue_start_pull_delay (0.1 s) they are pulled along the tongue at
/// tongue_victim_max_speed (175; tongue_victim_acceleration's 30 times that a second reaches it at once), along the ground
/// unless the mouth is over 30 above or below their chest, and taking tongue_drag_damage_amount (3) every
/// tongue_choke_damage_interval (1 s) while dragged on the ground;</item>
/// <item>it chokes them, tongue_choke_damage_amount (10) a second on Normal (Hard twice, Expert three times), once they come
/// within 48 of it across the ground; once hung up off the ground over tongue_vertical_choke_height (40) for
/// tongue_vertical_choke_time_off_ground (0.5 s) with the mouth above them; or, from tongue_no_progress_choke_early_delay
/// (1.5 s, tongue_no_progress_choke_early_ambush_delay's 0.5 s when it caught them from behind) after the hit, once they
/// have come no tongue_no_progress_tolerance (25) closer for tongue_no_progress_choke_time (0.5 s) and then
/// tongue_no_progress_damage_interval (0.5 s) more. Coming closer again ends that ground choke; hung up and stuck for
/// tongue_no_progress_break_interval (10 s), the tongue breaks;</item>
/// <item>it lets go when it takes tongue_break_from_damage_amount (50) after the hit, when it or its victim is shoved,
/// when its victim dies, or when it dies; the world coming between them bends the tongue round it instead
/// (tongue_bend_point_deflection 5, tongue_unbend). The next tongue waits tongue_hit_delay (20 s)
/// from then, and it retreats meanwhile to a spot no survivor sees within Smoker_escape_range (750);</item>
/// <item>within 50 it claws, smoker_pz_claw_dmg (4).</item>
/// </list>
/// </summary>
[Title( "L4D Smoker Tongue" )]
[Category( "Left 4 Dead" )]
public sealed class SmokerTongue : CreatureBehaviour, INpcPart, Component.IDamageable.IEvents
{
	const float TongueRange = 750, FlySpeed = 1000, AimDelay = 1.5f, LosForgiveness = 1, DropTime = 2, HitDelay = 20, MissDelay = 15;
	const float BreakDamage = 50, ChokeInterval = 1, ChokeDamage = 10, DragDamage = 3, Reach = 48;
	const float EarlyDelay = 1.5f, AmbushDelay = 0.5f, NoProgressTime = 0.5f, NoProgressDamageInterval = 0.5f, NoProgressBreak = 10, Tolerance = 25;
	const float VerticalHeight = 40, VerticalTime = 0.5f, EscapeRange = 750, BendDeflection = 5;
	/// <summary>tongue_health and tongue_bullet_radius: bullets passing this close to the held tongue wear it through.</summary>
	const float TongueHealth = 100, BulletRadius = 6;
	/// <summary>smoker_tongue_delay (1.5 s) by z_difficulty: doubled on Easy, none on Hard and Expert.</summary>
	static float TongueDelay => SpecialInfected.Skill switch { 0 => AimDelay * 2, 1 => AimDelay, _ => 0 };

	/// <summary>A sanity bound on the bend chain: a tongue wound round more than this snaps.</summary>
	const int MaxBends = 8;
	/// <summary>z_cough_cloud_radius and z_cough_cloud_expire; the screen effect is laid over again this often while inside.</summary>
	const float CoughRadius = 175, CoughExpire = 14, CoughRefresh = 1;
	/// <summary>The smoker_tongue rope's particles are 6 to 7 in radius and a Source rope is one particle radius wide; the line takes half of that.</summary>
	const float TongueWidth = 3.25f;
	/// <summary>Where the tongue's beam comes from when the model has no smoker_mouth attachment.</summary>
	const float MouthHeight = 62;
	/// <summary>Between smoker_tongue's two Color Random colours, (78, 56, 66) and (51, 36, 43).</summary>
	static readonly Color TongueColor = new( 65 / 255f, 46 / 255f, 55 / 255f );

	public enum Phase { None, Aim, Shoot, Drop, Reel, Choke, End }

	[Sync( SyncFlags.FromHost )] public Phase State { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeSince Since { get; set; }
	/// <summary>The flying or fallen tip of the tongue; held, it runs to the victim instead.</summary>
	[Sync( SyncFlags.FromHost )] Vector3 Tip { get; set; }
	[Sync( SyncFlags.FromHost )] GameObject Victim { get; set; }
	/// <summary>Where the held tongue bends round the world, when it does.</summary>
	/// <summary>Where the held tongue bends round the world, from its mouth to its victim.</summary>
	[Sync( SyncFlags.FromHost )] NetList<Vector3> Bends { get; set; } = new();

	string _prepare, _send, _sendIdle, _reel, _reelIdle, _choke, _end;
	string[] _swings = [];
	LineRenderer _beam;
	Vector3 _retreat;
	float _hurt, _tongueHurt, _flown, _best;
	TimeUntil _nextTongue, _nextVoice, _nextDamage, _nextPath;
	TimeSince _blind, _grabbed, _progressed, _offGround, _stuck;
	GameObject _spores, _sporeAttack;
	bool _hunting, _retreating, _ambush, _isStuck, _groundChoke, _heldChoke, _tongueOut;

	public override string Animation => State switch
	{
		Phase.Aim => _prepare,
		Phase.Shoot or Phase.Drop => Since < Duration( _send, 0 ) ? _send : _sendIdle,
		Phase.Reel => Since < Duration( _reel, 0 ) ? _reel : _reelIdle,
		Phase.Choke => _choke ?? _reelIdle,
		Phase.End => _end,
		_ => null
	};

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices =>
		[(_prepare, false), (_send, false), (_sendIdle, true), (_reel, false), (_reelIdle, true), (_choke, true), (_end, false)];

	public override IEnumerable<string> GestureChoices => _swings;

	public override bool AllowsRun => State == Phase.None;

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_prepare = sequences.FindActivity( "ACT_TERROR_SMOKER_PREPARE_TONGUE_LAUNCH" );
		_send = sequences.FindActivity( "ACT_TERROR_SMOKER_SENDING_OUT_TONGUE" );
		_sendIdle = sequences.FindActivity( "ACT_TERROR_SMOKER_SENDING_OUT_TONGUE_IDLE" );
		_reel = sequences.FindActivity( "ACT_TERROR_SMOKER_REELING_IN_TONGUE" );
		_reelIdle = sequences.FindActivity( "ACT_TERROR_SMOKER_REELING_IN_TONGUE_IDLE" );
		// Only the _IDLE of the critical attack has a clip
		_choke = sequences.FindActivity( "ACT_TERROR_SMOKER_CRITICAL_ATTACK_IDLE" );
		_end = sequences.FindActivity( "ACT_TERROR_SMOKER_END_TONGUE_ATTACK" );
		// Each Melee_0N swing has a Melee_0N_Delta that poses the arms alone
		_swings = [.. sequences.WithActivity( "ACT_TERROR_ATTACK" ).Select( s => sequences.Get( s.Name + "_Delta" ) )
			.Where( s => s is { Delta: true } && model.AnimationClips().ContainsKey( s.Name ) ).Select( s => s.Name )];
	}

	/// <summary>Host: a claw swing the creature has just started.</summary>
	public void Swing()
	{
		if ( _swings.Length > 0 ) PlayGesture( Game.Random.FromArray( _swings ) );
	}

	/// <summary>What the held tongue pulls its victim toward: the bend nearest them, else its mouth.</summary>
	internal Vector3 PullPoint => Bends.Count > 0 ? Bends[^1] : Mouth;

	/// <summary>The held tongue's path, mouth to chest.</summary>
	IEnumerable<Vector3> Path( Vector3 chest ) => [Mouth, .. Bends, chest];

	/// <summary>
	/// Host: whether the held tongue still runs to its victim. The world coming between bends it, tongue_bend_point_deflection (5)
	/// off what it struck, and again at each new obstacle; a bent tongue needs no sight of them past its last bend
	/// (tongue_bend_point_needs_LOS 0), and each bend straightens once the point before it sees them again (tongue_unbend).
	/// </summary>
	bool Unbroken( GameObject victim )
	{
		while ( Bends.Count > 0 && InView( Bends.Count > 1 ? Bends[^2] : Mouth, victim ) ) Bends.RemoveAt( Bends.Count - 1 );
		if ( InView( PullPoint, victim ) ) return true;
		if ( Bends.Count >= MaxBends ) return false;
		var tr = Trace( Scene.Trace.Ray( PullPoint, SmokerTongued.Chest( victim ) ).WithoutTags( "npc", "ragdoll", "player" ) );
		if ( !tr.Hit || tr.StartedSolid ) return false;
		Bends.Add( tr.HitPosition + tr.Normal * BendDeflection );
		return true;
	}

	/// <summary>Its mouth, where the tongue comes from.</summary>
	internal Vector3 Mouth => Npc?.Renderer?.GetAttachment( "smoker_mouth" ) is { } mouth ? mouth.Position : WorldPosition + Vector3.Up * MouthHeight;

	public override bool Think( GameObject target )
	{
		switch ( State )
		{
			case Phase.Aim: return Aiming();
			case Phase.Shoot: return Shooting();
			case Phase.Drop:
				if ( Since < DropTime ) return true;
				LetGo( MissDelay );
				return true;
			case Phase.Reel or Phase.Choke: return Holding();
			case Phase.End:
				if ( Since < Duration( _end, 0 ) ) return true;
				Enter( Phase.None );
				var cover = Infected.Cover( EscapeRange );
				_retreating = cover.HasValue;
				_retreat = cover ?? WorldPosition;
				_nextPath = 0;
				return false;
		}

		// L4D2's infected never head back to where they spawned: with no one left to chase it stands where it lost them
		if ( !target.IsValid() )
		{
			if ( !_hunting ) return false;
			Npc.Movement?.Stop();
			return true;
		}
		_hunting = true;

		if ( _nextVoice <= 0 )
		{
			_nextVoice = Game.Random.Float( 2, 4 );
			PlaySound( "SmokerZombie.Voice" );
		}

		if ( _nextTongue <= 0 && CanGrab( target ) && SpecialInfected.Range( WorldPosition, target ) >= SpecialInfected.ClawRange && Mouth.Distance( SmokerTongued.Chest( target ) ) <= TongueRange && InView( Mouth, target ) )
		{
			_retreating = false;
			Npc.Movement?.Stop();
			Victim = target;
			Enter( Phase.Aim );
			PlaySound( "SmokerZombie.Warn" );
			return true;
		}

		// SmokerRetreatToCover while its tongue recharges; a survivor at arm's reach gets clawed
		if ( _retreating && _nextTongue > 0 && SpecialInfected.Range( WorldPosition, target ) > SpecialInfected.ClawRange )
		{
			if ( WorldPosition.WithZ( 0 ).Distance( _retreat.WithZ( 0 ) ) > 32 )
			{
				if ( _nextPath <= 0 )
				{
					_nextPath = 0.4f;
					Npc.Movement?.MoveTo( _retreat, 16, Npc.PaceFor( true ) );
				}
				return true;
			}
			Npc.Movement?.Stop();
			Turn( target.WorldPosition );
			return true;
		}
		_retreating = false;
		return false;
	}

	void Enter( Phase phase )
	{
		State = phase;
		Since = 0;
	}

	/// <summary>A survivor it can grab: a living player no special infected holds.</summary>
	static bool CanGrab( GameObject target ) => Npcs.IsPlayer( target ) && Npcs.HealthOf( target ) is { Health: > 0 } && !SpecialInfected.IsHeld( target );

	bool Aiming()
	{
		var victim = Victim;
		if ( !victim.IsValid() || !CanGrab( victim ) || !InView( Mouth, victim ) )
		{
			Victim = null;
			Enter( Phase.None );
			return false;
		}
		// "Victim is close, attack!": it claws instead
		if ( SpecialInfected.Range( WorldPosition, victim ) < SpecialInfected.ClawRange )
		{
			Victim = null;
			Enter( Phase.None );
			return false;
		}
		Turn( victim.WorldPosition );
		if ( Since < TongueDelay ) return true;

		// The tongue leaves its mouth
		WorldRotation = Rotation.FromYaw( Rotation.LookAt( (victim.WorldPosition - WorldPosition).WithZ( 0 ) ).Yaw() );
		Tip = Mouth;
		_flown = 0;
		_blind = 0;
		PlaySound( "SmokerZombie.TongueAttack" );
		Enter( Phase.Shoot );
		return true;
	}

	bool Shooting()
	{
		var victim = Victim;
		if ( !victim.IsValid() || !CanGrab( victim ) )
		{
			Miss();
			return true;
		}
		var aim = SmokerTongued.Chest( victim );
		var tip = Tip;
		var step = MathF.Min( FlySpeed * Time.Delta, tip.Distance( aim ) );
		var next = tip + (aim - tip).Normal * step;
		var tr = Trace( Scene.Trace.Ray( tip, next ).WithoutTags( "npc", "ragdoll" ) );
		if ( tr.Hit && tr.GameObject?.Root == victim.Root || next.Distance( aim ) < 1 )
		{
			Grab( victim );
			return true;
		}
		Tip = tr.Hit ? tr.EndPosition : next;
		_flown += step;
		if ( InView( Tip, victim ) ) _blind = 0;
		if ( tr.Hit || _flown > TongueRange || _blind > LosForgiveness ) Miss();
		return true;
	}

	void Miss()
	{
		// Down it falls where it went
		var down = Trace( Scene.Trace.Ray( Tip, Tip + Vector3.Down * 1000 ).WithoutTags( "npc", "ragdoll", "player" ) );
		Tip = down.Hit ? down.EndPosition : Tip;
		Victim = null;
		Enter( Phase.Drop );
	}

	void Grab( GameObject victim )
	{
		Victim = victim;
		_hurt = 0;
		_tongueHurt = 0;
		_grabbed = 0;
		_progressed = 0;
		_offGround = 0;
		_isStuck = false;
		_groundChoke = false;
		_heldChoke = false;
		Bends.Clear();
		_best = WorldPosition.Distance( victim.WorldPosition );
		// An ambush: it caught them from behind
		var facing = victim.GetComponent<PlayerController>()?.EyeAngles.Forward ?? victim.WorldRotation.Forward;
		_ambush = facing.WithZ( 0 ).Dot( (WorldPosition - victim.WorldPosition).WithZ( 0 ).Normal ) < 0;
		_nextDamage = ChokeInterval;
		SmokerTongued.Apply( victim, GameObject );
		PlaySound( "SmokerZombie.TongueHit" );
		Npc.Movement?.Stop();
		Enter( Phase.Reel );
	}

	bool Holding()
	{
		var victim = Victim;
		var tongued = victim.IsValid() ? victim.GetComponent<SmokerTongued>() : null;
		if ( tongued?.By != GameObject || Npcs.HealthOf( victim ) is not { Health: > 0 } || !Unbroken( victim ) )
		{
			Release();
			return true;
		}
		Turn( victim.WorldPosition );

		var distance = WorldPosition.Distance( victim.WorldPosition );
		var across = WorldPosition.WithZ( 0 ).Distance( victim.WorldPosition.WithZ( 0 ) );
		var height = HeightAboveGround( victim );
		if ( height <= 2 ) _offGround = 0;

		// Progress: the victim came Tolerance closer than they have been
		if ( _best - distance > Tolerance )
		{
			_best = distance;
			_progressed = 0;
		}
		var noProgress = _grabbed >= (_ambush ? AmbushDelay : EarlyDelay) && _progressed > NoProgressTime;
		if ( noProgress && !_isStuck ) _stuck = 0;
		_isStuck = noProgress;
		// Hung up and getting nowhere, unchoked, the tongue gives
		if ( noProgress && height > 2 && State != Phase.Choke && _stuck > NoProgressBreak )
		{
			Release();
			return true;
		}

		// Reaching it or hanging from the tongue holds the choke until it lets go; a ground choke lasts while they get no closer
		_heldChoke |= across < Reach || height > VerticalHeight && _offGround > VerticalTime && PullPoint.z > SmokerTongued.Chest( victim ).z;
		_groundChoke = noProgress && height <= 2 && (_groundChoke || _stuck > NoProgressDamageInterval);
		var choking = _heldChoke || _groundChoke;
		if ( choking != (State == Phase.Choke) )
		{
			Enter( choking ? Phase.Choke : Phase.Reel );
			tongued.SetChoking( choking );
			_nextDamage = ChokeInterval;
		}

		if ( _nextDamage <= 0 )
		{
			_nextDamage = ChokeInterval;
			if ( choking ) Npc.Damage( victim, Mouth, SmokerTongued.Chest( victim ), "choke", ChokeDamage * SpecialInfected.Skill switch { 2 => 2, 3 => 3, _ => 1 } );
			else if ( height <= 2 && _grabbed > 0.1f ) Npc.Damage( victim, Mouth, SmokerTongued.Chest( victim ), "choke", DragDamage );
		}
		return true;
	}

	/// <summary>How far the survivor's feet are off the ground under them.</summary>
	float HeightAboveGround( GameObject victim )
	{
		var feet = victim.WorldPosition + Vector3.Up * 2;
		var tr = Scene.Trace.Ray( feet, feet + Vector3.Down * 1000 ).IgnoreGameObjectHierarchy( victim ).WithoutTags( "trigger", "player", "npc", "ragdoll" ).Run();
		return tr.Hit ? tr.Distance - 2 : 1000;
	}

	/// <summary>Host: lets its victim go, or takes back a tongue that missed, and waits for the next.</summary>
	public void Release()
	{
		if ( State is Phase.Reel or Phase.Choke ) LetGo( HitDelay );
		else if ( State is Phase.Aim or Phase.Shoot ) LetGo( MissDelay );
	}

	void LetGo( float delay )
	{
		if ( Victim.IsValid() && Victim.GetComponent<SmokerTongued>() is { } tongued && tongued.By == GameObject )
			tongued.Free();
		var held = State is Phase.Shoot or Phase.Drop or Phase.Reel or Phase.Choke;
		Victim = null;
		Bends.Clear();
		_nextTongue = delay;
		if ( held ) PlaySound( "SmokerZombie.TongueRetract" );
		Enter( _end is null ? Phase.None : Phase.End );
	}

	/// <summary>A bullet flew from one point to another: whatever held tongue it passed within tongue_bullet_radius of takes its damage.</summary>
	internal static void Shot( Scene scene, Vector3 from, Vector3 to, float damage )
	{
		foreach ( var tongue in scene.GetAllComponents<SmokerTongue>() )
		{
			if ( tongue.State is not (Phase.Reel or Phase.Choke) || !tongue.Victim.IsValid() ) continue;
			var chest = SmokerTongued.Chest( tongue.Victim );
			var near = tongue.Path( chest ).Zip( tongue.Path( chest ).Skip( 1 ) ).Min( leg => Gap( from, to, leg.First, leg.Second ) );
			if ( near <= BulletRadius ) tongue.TongueHit( damage );
		}
	}

	/// <summary>Closest distance between two segments, sampled finely enough for a 6-unit radius.</summary>
	static float Gap( Vector3 a, Vector3 b, Vector3 c, Vector3 e )
	{
		var steps = Math.Clamp( (int)(c.Distance( e ) / 2), 1, 512 );
		var ray = new Line( a, b );
		var best = float.MaxValue;
		for ( var i = 0; i <= steps; i++ )
			best = MathF.Min( best, ray.Distance( Vector3.Lerp( c, e, i / (float)steps ) ) );
		return best;
	}

	[Rpc.Host]
	void TongueHit( float damage )
	{
		if ( State is not (Phase.Reel or Phase.Choke) ) return;
		_tongueHurt += damage;
		if ( _tongueHurt >= TongueHealth ) Release();
	}

	void INpcPart.OnNpcHurt( Component.IDamageable.DamageEvent damage )
	{
		if ( State is not (Phase.Reel or Phase.Choke) ) return;
		_hurt += damage.AcceptedDamage;
		if ( _hurt >= BreakDamage ) Release();
	}

	void INpcPart.OnNpcDeath( Component.IDamageable.DeathEvent death )
	{
		Release();
		var chest = GameObject.GetBounds().Center;
		DeathCloud( chest, MountContent.Of( GameObject ) );
	}

	/// <summary>The body drops both tongues, the one in its mouth and the strand hanging from it, as CSmoker's death sets them.</summary>
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( e.Victim != GameObject || !e.Ragdoll.IsValid() || e.Ragdoll.GetComponentInChildren<SkinnedModelRenderer>() is not { } body ) return;
		body.SetBodyGroup( "tongue", 1 );
		body.SetBodyGroup( "mulletTongue", 1 );
	}

	/// <summary>Its death: the smoke it bursts into, smoker_smokecloud, and SmokerZombie.Explode.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void DeathCloud( Vector3 at, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "smoker_smokecloud", new Transform( at ), mount );
		MountedEffects.Spawn( "smoker_smokecloud_camera", new Transform( at + Vector3.Up * 24 ), mount );
		if ( Sounds.Sound( "SmokerZombie.Explode", mount ) is { } sound ) Sound.Play( sound, at );
		_ = Cough( Game.ActiveScene, at, mount );
	}

	/// <summary>
	/// On each client, while the cloud lasts (z_cough_cloud_expire, 14 s): their own survivor within z_cough_cloud_radius (175)
	/// of it sees smoker_screen_effect over their view.
	/// </summary>
	// shortcut: the survivor's Coughing speech needs a survivor character's voice, which the player's model has none of
	static async Task Cough( Scene scene, Vector3 at, string mount )
	{
		RealTimeSince age = 0, shown = CoughRefresh;
		while ( age < CoughExpire && scene.IsValid() )
		{
			var player = scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
			if ( player.IsValid() && player.EyePosition.Distance( at ) <= CoughRadius && shown >= CoughRefresh && scene.Camera is { } camera )
			{
				MountedEffects.Attach( "smoker_screen_effect", camera.GameObject, mount, new Transform( Vector3.Forward * 8 ) );
				shown = 0;
			}
			await GameTask.DelaySeconds( 0.1f );
		}
	}

	/// <summary>The spores it trails while alive, smoker_spore_trail, and those its mouth spits while the tongue is out, smoker_spore_attack.</summary>
	void UpdateSpores( SkinnedModelRenderer body )
	{
		var alive = body.IsValid() && Npc.IsValid() && Npcs.HealthOf( GameObject ) is { Health: > 0 };
		if ( alive && !_spores.IsValid() ) _spores = MountedEffects.Attach( "smoker_spore_trail", GameObject, MountContent.Of( GameObject ) );
		else if ( !alive && _spores.IsValid() ) _spores.Destroy();

		var attacking = alive && State is Phase.Aim or Phase.Shoot or Phase.Drop or Phase.Reel or Phase.Choke;
		if ( attacking && !_sporeAttack.IsValid() ) _sporeAttack = MountedEffects.Attach( "smoker_spore_attack", GameObject, MountContent.Of( GameObject ) );
		else if ( !attacking && _sporeAttack.IsValid() ) _sporeAttack.Destroy();
		if ( _sporeAttack.IsValid() ) _sporeAttack.WorldPosition = Mouth;
	}

	// Dead, the creature's parts stop updating: the tongue must not hang in the air
	protected override void OnDisabled()
	{
		if ( _beam.IsValid() ) _beam.Enabled = false;
		_spores?.Destroy();
		_sporeAttack?.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost && Victim.IsValid() && Victim.GetComponent<SmokerTongued>() is { } tongued && tongued.By == GameObject )
			tongued.Free();
		_beam?.GameObject.Destroy();
	}

	/// <summary>On every client: the tongue, from its mouth to the tip or the survivor it holds; the tongue in its mouth hides while it is out.</summary>
	protected override void OnPreRender()
	{
		if ( Application.IsDedicatedServer ) return;
		// Dead, the creature is gone and so is its tongue
		var body = Npc?.Renderer;
		UpdateSpores( body );
		var end = !body.IsValid() ? null : State switch
		{
			Phase.Shoot or Phase.Drop => Tip,
			Phase.Reel or Phase.Choke when Victim.IsValid() => SmokerTongued.Chest( Victim ),
			_ => (Vector3?)null
		};
		if ( _tongueOut != end.HasValue && body.IsValid() )
		{
			_tongueOut = end.HasValue;
			body.SetBodyGroup( "tongue", _tongueOut ? 1 : 0 );
		}
		if ( end is null )
		{
			if ( _beam.IsValid() ) _beam.Enabled = false;
			return;
		}
		if ( !_beam.IsValid() )
		{
			_beam = MountedEffects.AddBeam( GameObject, "particle/smoker_tongue_beam", MountContent.Of( GameObject ) );
			if ( !_beam.IsValid() ) return;
			// A translucent Cable material, not an additive beam
			_beam.Additive = false;
			_beam.Attributes.SetCombo( "D_SOURCE_ALPHA_BLEND", true );
		}
		MountedEffects.SetBeam( _beam, Mouth, end.Value, TongueWidth, 255, TongueColor );
		if ( Bends.Count > 0 && State is Phase.Reel or Phase.Choke ) _beam.VectorPoints = [.. Path( end.Value )];
		else if ( _beam.VectorPoints.Count != 2 ) _beam.VectorPoints = [Mouth, end.Value];
	}

	void Turn( Vector3 point )
	{
		if ( (point - WorldPosition).WithZ( 0 ) is { Length: > 1 } toward )
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( toward ), Time.Delta * 10 );
	}

	SpecialInfected Infected => (SpecialInfected)Npc;

	/// <summary>Nothing solid between a point and the survivor's chest.</summary>
	bool InView( Vector3 from, GameObject target )
	{
		var tr = Trace( Scene.Trace.Ray( from, SmokerTongued.Chest( target ) ).WithoutTags( "npc", "ragdoll" ) );
		return !tr.Hit || tr.GameObject?.Root == target.Root;
	}

	SceneTraceResult Trace( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
}

/// <summary>
/// A survivor a Smoker's tongue holds: helpless, pulled toward the Smoker along the tongue, then held still while choked,
/// until it lets go. Added once and kept, as <see cref="HunterPinned"/> is: the host writes who holds them and whether
/// they are choked, the survivor's own client moves them.
/// </summary>
[Hide]
public sealed class SmokerTongued : Component
{
	/// <summary>tongue_start_pull_delay.</summary>
	const float PullDelay = 0.1f;
	/// <summary>tongue_victim_max_speed.</summary>
	const float PullSpeed = 175;
	/// <summary>The tongue is on their chest, this far above their feet, as CTongue pulls them by it.</summary>
	const float ChestHeight = 48;

	internal static Vector3 Chest( GameObject victim ) => victim.WorldPosition + Vector3.Up * ChestHeight;
	/// <summary>Within this height of their chest the mouth drags them along the ground; past it, it lifts them.</summary>
	const float LiftHeight = 30;
	const float StepSize = 18;

	[Sync( SyncFlags.FromHost )] public GameObject By { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Choking { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeSince Grabbed { get; set; }

	bool Held => By.IsValid();
	IDisposable _fixed, _update;
	Vector3? _hold;
	bool _viewing, _wasThirdPerson;

	internal static bool IsHeld( GameObject victim ) => victim.GetComponent<SmokerTongued>() is { Held: true };

	internal static void Apply( GameObject victim, GameObject smoker )
	{
		var tongued = victim.GetComponent<SmokerTongued>();
		var first = !tongued.IsValid();
		if ( first ) tongued = victim.AddComponent<SmokerTongued>();
		tongued.By = smoker;
		tongued.Choking = false;
		tongued.Grabbed = 0;
		if ( first ) victim.Network.Refresh( tongued );
	}

	internal void SetChoking( bool choking ) => Choking = choking;

	/// <summary>Host: lets the survivor go.</summary>
	internal void Free()
	{
		By = null;
		Choking = false;
	}

	/// <summary>Host: a teammate's shove frees a survivor a tongue holds.</summary>
	internal static void Shoved( GameObject victim )
	{
		if ( victim.GetComponent<SmokerTongued>() is { Held: true } tongued )
			tongued.By.GetComponent<SmokerTongue>()?.Release();
	}

	protected override void OnStart()
	{
		if ( GetComponent<PlayerController>() is not { IsProxy: false } ) return;
		_fixed = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, Pull, nameof( SmokerTongued ), "Tongued survivor movement" );
		_update = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, Disarm, nameof( SmokerTongued ), "Tongued survivor actions" );
	}

	void Pull()
	{
		if ( !Held )
		{
			_hold = null;
			return;
		}
		Disarm();
		var player = GetComponent<PlayerController>();
		if ( !player.IsValid() ) return;
		var position = player.WorldPosition;
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;

		// Choked, they stay where the choke caught them: hung up under a mouth above them, else stood on the ground
		if ( Choking )
		{
			var above = (By.GetComponent<SmokerTongue>()?.PullPoint ?? position).z - (position.z + ChestHeight) > LiftHeight;
			_hold ??= above ? position : player.TraceBody( position, position - Vector3.Up * 256, 1, 1 ).EndPosition;
			player.WorldPosition = _hold.Value;
			player.PreventGrounding( Time.Delta * 2 );
			return;
		}
		_hold = null;
		if ( Grabbed < PullDelay ) return;

		var mouth = By.GetComponent<SmokerTongue>()?.PullPoint ?? By.WorldPosition;
		var toward = mouth - (position + Vector3.Up * ChestHeight);
		// A mouth far below drags them flat off the edge, and pulls them down once they are over it
		var lifted = toward.z > LiftHeight || player.IsAirborne;
		var along = lifted ? toward : toward.WithZ( 0 );
		if ( along.Length < 1 ) return;
		var step = along.Normal * MathF.Min( PullSpeed * Time.Delta, along.Length );
		var end = Slide( player, position, step );
		// On the ground they step up what Source's movement would, StepSize (18) high
		if ( !player.IsAirborne && end.WithZ( 0 ).Distance( position.WithZ( 0 ) ) < step.WithZ( 0 ).Length * 0.9f )
		{
			var up = player.TraceBody( position, position + Vector3.Up * StepSize, 1, 1 ).EndPosition;
			var over = Slide( player, up, step );
			var down = player.TraceBody( over, over - Vector3.Up * StepSize, 1, 1 );
			if ( !down.StartedSolid && down.EndPosition.WithZ( 0 ).Distance( position.WithZ( 0 ) ) > end.WithZ( 0 ).Distance( position.WithZ( 0 ) ) )
				end = down.EndPosition;
		}
		if ( lifted ) player.PreventGrounding( Time.Delta * 2 );
		player.WorldPosition = end;
	}

	/// <summary>Moves their body by a step, sliding along what it runs into, as a move does.</summary>
	static Vector3 Slide( PlayerController player, Vector3 from, Vector3 step )
	{
		var tr = player.TraceBody( from, from + step, 1, 1 );
		if ( !tr.Hit || tr.StartedSolid ) return tr.EndPosition;
		var rest = step * (1 - tr.Fraction);
		rest -= tr.Normal * rest.Dot( tr.Normal );
		return player.TraceBody( tr.EndPosition, tr.EndPosition + rest, 1, 1 ).EndPosition;
	}

	void Disarm()
	{
		if ( !Held ) return;
		Input.AnalogMove = Vector3.Zero;
		foreach ( var action in Moves ) Input.Clear( action );
		if ( Choking ) foreach ( var action in Hands ) Input.Clear( action );
	}

	// Dragged, they can still shoot and shove (their guns take tongue_victim_accuracy_penalty); the choke binds their arms
	static readonly string[] Moves = ["jump", "duck", "use", "run"];
	static readonly string[] Hands = ["attack1", "attack2", "reload"];

	/// <summary>tongue_victim_accuracy_penalty (0.133), which CTerrorGun adds ten times over to a tongued survivor's spread.</summary>
	internal const float AccuracyPenalty = 0.133f * 10;

	/// <summary>On their own screen: seen from behind while the tongue chokes them; dragged, they keep their own eyes to shoot from.</summary>
	protected override void OnPreRender()
	{
		var player = GetComponent<PlayerController>();
		if ( !player.IsValid() || player.IsProxy ) return;
		if ( Held && Choking && !_viewing )
		{
			_viewing = true;
			_wasThirdPerson = player.ThirdPerson;
			player.ThirdPerson = true;
		}
		else if ( !(Held && Choking) && _viewing )
		{
			_viewing = false;
			player.ThirdPerson = _wasThirdPerson;
		}
	}

	protected override void OnFixedUpdate()
	{
		// The smoker is gone without letting go (removed, or its host left): free the survivor
		if ( Networking.IsHost && Held && By.GetComponent<SmokerTongue>() is not { State: SmokerTongue.Phase.Reel or SmokerTongue.Phase.Choke } )
			Free();
	}

	protected override void OnDestroy()
	{
		_fixed?.Dispose();
		_update?.Dispose();
	}
}
