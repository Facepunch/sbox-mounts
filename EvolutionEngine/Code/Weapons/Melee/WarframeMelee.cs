using System;

namespace EvolutionEngine;

/// <summary>
/// A melee weapon with the attacks that it has in the game. Which combo it does depends on where the player walks, and there are
/// other attacks for crouching, for the air and for the right mouse button. The player who holds it decides what it hits.
/// </summary>
public sealed partial class WarframeMelee : BaseCombatWeapon
{
	enum Phase
	{
		Idle,
		/// <summary>Charges, or falls towards the ground.</summary>
		Windup,
		Strike,
		/// <summary>Goes back to how the player normally stands.</summary>
		Recover
	}

	/// <summary>How long a click counts when it comes too early, in seconds.</summary>
	const float InputMemory = 0.35f;
	const float ChargeTime = 0.7f;
	const float FallSpeed = 1100, LongestFall = 4;
	/// <summary>The fastest that an attack moves the player, in inches per second.</summary>
	const float LungeSpeed = 420;
	/// <summary>How far down the player has to look for a slam, in degrees.</summary>
	const float SlamAngle = 35;

	/// <summary>The combo counter goes up a level each time it has this many hits, and is lost when there are none for a while.</summary>
	const int HitsPerLevel = 20, HighestLevel = 12;
	const float ComboTime = 5;

	const float SweepRadius = 7, KickRadius = 13;

	/// <summary>The weapon's entry in Packages.bin, which has its stance.</summary>
	[Property] public string GamePath { get; set; }
	[Property] public float Damage { get; set; }
	/// <summary>How fast the animations play.</summary>
	[Property] public float AttackSpeed { get; set; } = 1;
	/// <summary>The ends of the weapon, which stands upright in its model.</summary>
	[Property] public float BladeTop { get; set; }
	[Property] public float BladeBottom { get; set; }
	/// <summary>The weapon as it lies on the ground.</summary>
	[Property] public GameObject Dropped { get; set; }

	/// <summary>Hits for the combo counter. Only the player who holds the weapon knows it.</summary>
	public int ComboHits { get; private set; }
	public int ComboLevel => Math.Min( 1 + ComboHits / HitsPerLevel, HighestLevel );

	internal bool IsAttacking => _phase is Phase.Windup or Phase.Strike;

	static MeleeLibrary Library => (Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount)?.Melee;

	MeleeStance _stance;
	Phase _phase;
	MeleeMove _move;
	MeleeAttack _attack;
	MeleeClip _clip, _windup;
	/// <summary>How far the clip of the phase is, from 0 to 1.</summary>
	float _progress;
	float _level = 1;
	int _nextIndex;
	RealTimeSince _sinceAttack;
	TimeUntil _lightWanted, _heavyWanted, _comboLeft, _nextSlam;
	TimeSince _sinceFall;

	readonly HashSet<object> _struck = [];
	int _sweep = -1;
	bool _assisted, _struckWorld, _slammed;

	MeleeStance Stance
	{
		get
		{
			if ( _stance is null && !string.IsNullOrEmpty( GamePath ) ) _stance = Library?.Stance( GamePath );
			return _stance;
		}
	}

	// ---- What the player wants ----

	protected override void Think()
	{
		if ( Input.Pressed( "attack1" ) ) _lightWanted = InputMemory;
		if ( Input.Pressed( "attack2" ) ) _heavyWanted = InputMemory;
		if ( _comboLeft <= 0 ) ComboHits = 0;
	}

	protected override bool WantsPrimaryAttack() => Input.Down( "attack1" ) || _lightWanted > 0;
	protected override bool WantsSecondaryAttack() => _heavyWanted > 0;
	protected override bool WantsReload() => false;

	bool IsReady => Stance is not null && (_phase is Phase.Idle or Phase.Recover || (_phase == Phase.Strike && _progress >= _attack.Next));

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && IsReady;
	public override bool CanSecondaryAttack() => base.CanSecondaryAttack() && IsReady;

	public override void PrimaryAttack()
	{
		_lightWanted = 0;
		Begin( ChooseMove() );
	}

	public override void SecondaryAttack()
	{
		_heavyWanted = 0;
		var move = ChooseMove();
		Begin( move == MeleeMove.Slam ? MeleeMove.HeavySlam : move == MeleeMove.Air ? move : MeleeMove.Heavy );
	}

	MeleeMove ChooseMove()
	{
		if ( Owner is not { } player || !player.IsValid() ) return MeleeMove.Neutral;
		if ( !player.IsOnGround ) return player.EyeAngles.pitch > SlamAngle || player.IsDucking || Input.Down( "duck" ) ? MeleeMove.Slam : MeleeMove.Air;
		var walk = Rotation.FromYaw( -player.EyeAngles.yaw ) * player.WishVelocity;
		if ( walk.Length < 10 ) return MeleeMove.Neutral;
		if ( player.IsDucking ) return MeleeMove.Slide;
		return MathF.Abs( walk.y ) > MathF.Abs( walk.x ) * 1.5f ? MeleeMove.Strafe : walk.x > 0 ? MeleeMove.Forward : MeleeMove.Back;
	}

	void Begin( MeleeMove move )
	{
		if ( Stance[move].Length == 0 ) move = MeleeMove.Neutral;
		int index = move == _move && _sinceAttack < 0.7f ? _nextIndex : 0;
		index %= Stance[move].Length;
		_level = 1;
		if ( move is MeleeMove.Heavy or MeleeMove.HeavySlam )
		{
			// A heavy attack uses up the combo counter.
			_level = ComboLevel;
			ComboHits = 0;
		}
		Play( (int)move, index );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Play( int move, int index )
	{
		if ( Stance?[(MeleeMove)move].ElementAtOrDefault( index ) is not { } attack || Library.Clip( attack.Clip ) is not { } clip ) return;
		KeepPose();
		(_move, _attack, _clip, _nextIndex, _progress) = ((MeleeMove)move, attack, clip, index + 1, 0);
		_windup = _move is MeleeMove.Heavy or MeleeMove.Slam or MeleeMove.HeavySlam ? Library.Clip( attack.Windup ) : null;
		_phase = _windup is null && _move is not (MeleeMove.Slam or MeleeMove.HeavySlam) ? Phase.Strike : Phase.Windup;
		_sinceFall = 0;
		StartStrike();
		if ( IsFalling ) PlayFall();
	}

	void StartStrike()
	{
		_sweep = -1;
		_slammed = false;
		_struck.Clear();
	}

	// ---- The attack itself, which every player's game plays for itself ----

	bool IsFalling => _phase == Phase.Windup && _move is MeleeMove.Slam or MeleeMove.HeavySlam;

	void Advance()
	{
		switch ( _phase )
		{
			case Phase.Windup:
				float start = _progress;
				_progress += Time.Delta / (IsFalling ? MathF.Max( _windup?.Duration ?? 1, 0.1f ) : ChargeTime);
				if ( IsFalling )
				{
					_progress %= 1;
					if ( !IsProxy && _sinceFall > LongestFall ) Land( WorldPosition, false );
				}
				else
				{
					PlayEvents( _attack.WindupEvents, start );
					ShowEvents( _attack.WindupEvents, start );
					if ( _progress >= 1 ) Strike();
				}
				break;
			case Phase.Strike:
				float before = _progress;
				_progress += Time.Delta * AttackSpeed / MathF.Max( _clip.Duration, 0.1f );
				PlaySwings( before );
				ShowEvents( _attack.Events, before );
				if ( !IsProxy ) Hit( before );
				_sinceAttack = 0;
				if ( _progress >= 1 ) _phase = Phase.Recover;
				break;
		}
	}

	void Strike()
	{
		KeepPose();
		(_phase, _progress) = (Phase.Strike, 0);
		StartStrike();
	}

	void Hit( float before )
	{
		// Fast attacks turn far in one frame, so this looks at the moments in between.
		int steps = Math.Clamp( (int)MathF.Ceiling( (_progress - before) * _clip.Duration * 60 ), 1, 8 );
		for ( int i = 1; i <= steps; i++ )
		{
			float at = MathX.Lerp( before, _progress, i / (float)steps );
			for ( int j = 0; j < _attack.Sweeps.Length; j++ )
			{
				var sweep = _attack.Sweeps[j];
				if ( at < sweep.Start || at > sweep.End ) continue;
				if ( j > _sweep )
				{
					_sweep = j;
					_assisted = _struckWorld = false;
					_struck.Clear();
				}
				if ( TryPose( at ) is { } place ) Sweep( sweep, place );
				if ( !_assisted && at >= (sweep.Start + sweep.End) / 2 )
				{
					_assisted = true;
					HitCrosshair( sweep );
				}
			}
			if ( _attack.SlamTime is { } slam && at >= slam && !_slammed )
			{
				_slammed = true;
				if ( TryPose( at ) is { } place ) SlamAt( place.PointToWorld( _body.RightWeapon.PointToWorld( Vector3.Up * BladeTop ) ) );
			}
		}
	}

	/// <summary>Everything between the player's chest and the weapon is hit.</summary>
	void Sweep( MeleeSweep sweep, Transform place )
	{
		var chest = place.PointToWorld( _body.Chest );
		if ( sweep.Limb is 2 or 3 or 4 )
		{
			Trace( sweep, chest, place.PointToWorld( _body.Limb( sweep.Limb ) ), KickRadius );
			return;
		}
		var weapon = sweep.Limb == 1 && HasOffHand ? _body.LeftWeapon : _body.RightWeapon;
		float end = sweep.Limb == 1 && !HasOffHand && BladeBottom < -20 ? BladeBottom : BladeTop;
		for ( int i = 1; i <= 3; i++ ) Trace( sweep, chest, place.PointToWorld( weapon.PointToWorld( Vector3.Up * end * i / 3 ) ), SweepRadius );
	}

	/// <summary>What the player aims at is always hit when it is close enough, because it is hard to tell how far a swing reaches.</summary>
	void HitCrosshair( MeleeSweep sweep )
	{
		var aim = AimRay;
		var (from, direction) = (aim.Position, aim.Forward);
		if ( Owner is { ThirdPerson: true } player && player.IsValid() )
		{
			// The crosshair belongs to the camera, but the reach is that of the player.
			var target = Scene.Trace.Ray( aim, 4096 ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "playercontroller", "trigger" ).UseHitboxes().Run();
			var eyes = player.EyeTransform;
			from = eyes.Position;
			if ( target.Hit && !target.StartedSolid ) direction = (target.HitPosition - from).Normal;
			// Something between the camera and the player must not turn the attack around.
			if ( Vector3.Dot( direction, eyes.Forward ) <= 0 ) direction = eyes.Forward;
		}
		Trace( sweep, from, from + direction * (50 + MathF.Max( BladeTop, 20 )), 5, true );
	}

	void Trace( MeleeSweep sweep, Vector3 from, Vector3 to, float radius, bool onlyDamageable = false )
	{
		var hits = Scene.Trace.Ray( from, to ).Radius( radius ).IgnoreGameObjectHierarchy( Holder.GameObject )
			.WithoutTags( "playercontroller", "trigger", "playerclip" ).UseHitboxes().RunAll();
		foreach ( var hit in hits )
		{
			if ( !hit.Hit || !hit.GameObject.IsValid() ) continue;
			var target = hit.GameObject.GetComponentInParent<IDamageable>();
			bool moves = target is not null || hit.GameObject.GetComponentInParent<Rigidbody>() is not null;
			if ( !moves )
			{
				// The world stops the trace but not the swing. Feet are on the floor all the time, so that does not count.
				if ( !onlyDamageable && !_struckWorld && hit.Normal.z < 0.7f )
				{
					_struckWorld = true;
					ShowHit( hit );
				}
				return;
			}
			if ( !_struck.Add( (object)target ?? hit.GameObject.Root ) ) continue;
			ShootBullet( hit, Damage * sweep.Damage * _level, 1500 * sweep.Damage );
			ShowHit( hit );
			GetComponent<WeaponElement>()?.Strike( hit.GameObject, hit.HitPosition, hit.Surface );
			_punch += 0.5f;
			if ( target is null || _move is MeleeMove.Heavy or MeleeMove.HeavySlam ) continue;
			ComboHits = Math.Min( ComboHits + Math.Max( sweep.ComboHits, 1 ), HitsPerLevel * (HighestLevel - 1) );
			_comboLeft = ComboTime;
		}
	}

	void ShowHit( SceneTraceResult hit ) => ShootEffects( new ShotEffect( hit.HitPosition, true, hit.Normal, hit.GameObject, hit.Surface, NoEvents: true ) );

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( !shot.Hit ) return;
		PlayHit( shot );
		if ( !ShowGameHit( shot ) ) ImpactPrefab( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal, GetShotDirection( shot ) );
	}

	// ---- Slams ----

	/// <summary>The end of a fall. Without ground there is nothing to slam into.</summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Land( Vector3 position, bool onGround )
	{
		if ( !IsFalling ) return;
		if ( !onGround )
		{
			_phase = Phase.Recover;
			return;
		}
		Strike();
		_slammed = true;
		if ( !IsProxy ) SlamAt( position );
	}

	void SlamAt( Vector3 position )
	{
		var ground = Scene.Trace.Ray( position + Vector3.Up * 40, position - Vector3.Up * 60 ).IgnoreGameObjectHierarchy( Holder.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		_punch += 3;
		RequestSlam( ground.Hit ? ground.HitPosition : position, _move is MeleeMove.HeavySlam or MeleeMove.Heavy, _level );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestSlam( Vector3 position, bool heavy, float level )
	{
		// The owner says where it was, so make sure that it is near the player.
		if ( Holder?.GameObject is not { } holder || Stance is null || _nextSlam > 0 || !position.IsFinite || position.Distance( holder.WorldPosition ) > 250 || !float.IsFinite( level ) ) return;
		_nextSlam = 0.2f;
		var slam = heavy ? Stance.HeavySlam : Stance.Slam;
		float radius = slam.Radius * ModelLoader.InchesPerMeter, damage = Damage * slam.Damage * Math.Clamp( level, 1, HighestLevel );
		foreach ( var target in Scene.FindInPhysics( new Sphere( position, radius ) ).Select( x => x.Root ).Where( x => x != holder.Root ).Distinct().ToList() )
		{
			var centre = target.GetBounds().Center;
			if ( !EntityEffects.CanSee( holder, position + Vector3.Up * 20, target, centre ) ) continue;
			float left = 1 - Math.Clamp( target.GetBounds().ClosestPoint( position ).Distance( position ) / radius, 0, 1 ) * slam.Falloff;
			var push = ((centre - position).WithZ( 0 ).Normal * 200 + Vector3.Up * 300) * left;
			if ( target.GetComponent<Rigidbody>() is { MotionEnabled: true } body && target.GetComponent<PlayerController>() is null ) body.Velocity += push;
			target.GetComponentInChildren<IDamageable>()?.OnDamage( new DamageInfo( damage * left, holder, GameObject ) { Origin = position, Position = centre, Tags = new TagSet( ["melee"] ) } );
		}
		ShowSlam( position, radius, heavy );
	}

	// ---- How attacks move the player ----

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || Owner is not { } player || !player.IsValid() || !player.Body.IsValid() ) return;
		if ( IsFalling ) Fall( player );
		else if ( _phase == Phase.Strike && player.IsOnGround && _move is MeleeMove.Forward or MeleeMove.Slide or MeleeMove.Heavy ) Lunge( player );
	}

	void Fall( PlayerController player )
	{
		var feet = player.WorldPosition;
		var below = Scene.Trace.Ray( feet + Vector3.Up * 10, feet - Vector3.Up * (FallSpeed * Time.Delta * 5 + 10) ).Radius( 8 ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		// It slows down before the ground, because the Sandbox game hurts players who land faster than 512.
		player.Body.Velocity = player.Body.Velocity.WithZ( below.Hit ? -480 : -FallSpeed );
		if ( player.IsOnGround || (below.Hit && below.Distance < 18) ) Land( feet, true );
	}

	void Lunge( PlayerController player )
	{
		float step = Time.Delta * AttackSpeed / MathF.Max( _clip.Duration, 0.1f );
		var facing = Rotation.FromYaw( player.EyeAngles.yaw );
		var speed = facing * (_clip.Travel( _progress, _progress + step ) / Time.Delta);
		if ( speed.Length < player.Velocity.WithZ( 0 ).Length ) return;
		var ahead = Scene.Trace.Ray( player.EyePosition, player.EyePosition + facing.Forward * 45 ).Radius( 10 ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		if ( ahead.Hit ) return;
		player.Body.Velocity = speed.ClampLength( LungeSpeed ).WithZ( player.Body.Velocity.z );
	}
}
