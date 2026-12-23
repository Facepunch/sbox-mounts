using Sandbox.Npcs;

namespace Marathon.Game;

/// <summary>
/// A Marathon enemy. The host decides what it does; <see cref="EnemyAnimator"/> shows it everywhere.
/// The bodies, clips, health and turning speeds are the game's. How each kind behaves follows the
/// game's own codex and players' descriptions; the timings are the mount's. See docs/enemies.md.
/// </summary>
[Title( "Marathon Enemy" ), Category( "Marathon" )]
public sealed class MarathonEnemy : BaseNpc
{
	const float Metre = 39.37f;

	[Property] public string Kind { get; set; }
	[Property] public EnemyAnimator Body { get; set; }
	[Property] public BaseWeaponModel GunModel { get; set; }
	[Property] public GameObject HeadBox { get; set; }
	[Property] public GameObject ChestBox { get; set; }
	[Property] public GameObject BarrierBox { get; set; }

	[Sync] public float Shield { get; set; }

	/// <summary>What is left of the sheet of hard light it holds in front of it. Once broken it stays broken.</summary>
	[Sync] public float Barrier { get; set; }

	public const string BarrierTag = "barrier", WeakPointTag = "barrier_weak", BlastTag = "marathon_blast";
	const float WeakPointDamage = 3;
	bool BarrierUp => Barrier > 0 && !dying && Mood >= 0;
	[Sync] Vector3 AimPoint { get; set; }
	[Sync] bool Aiming { get; set; }
	[Sync] bool Looking { get; set; }
	[Sync] bool Cloaked { get; set; }
	[Sync] bool Charging { get; set; }
	[Sync] Vector3 Moving { get; set; }
	[Sync] int Mood { get; set; }

	EnemyKind kind;
	EnemyKind Info => kind ??= EnemyCatalog.Find( Kind );
	WeaponCatalog.Stats Stats => Info?.Weapon is { } w && WeaponCatalog.Weapons.TryGetValue( w, out var s ) ? s : null;

	// What it knows.
	GameObject target;
	Vector3 lastKnown, home;
	bool visible;
	TimeSince sinceSeen = 999, sinceSpotted = 0, sinceHurt = 999;
	float reaction;

	// What it is doing.
	Vector3? spot;
	TimeUntil nextSpot, nextShot, nextBurst, nextEvade, nextSpecial, nextMelee, busy, nextCloak, nextKnock, nextJolt;
	int shotsLeft, shotsFired, squadPlace;
	float chargeTime;
	Vector3 lastPosition, swayFrom, sway;
	bool dying;

	/// <summary>Whatever part of something takes its damage: a player, another NPC, or nothing.</summary>
	internal static Component.IDamageable Living( GameObject go )
	{
		if ( !go.IsValid() ) return null;
		if ( go.Components.Get<BaseNpc>( FindMode.EnabledInSelf | FindMode.InAncestors ) is { } npc ) return npc as Component.IDamageable;
		return go.Root.Tags.Has( "player" ) ? go.Components.Get<Component.IDamageable>( FindMode.EnabledInSelf | FindMode.InAncestors ) : null;
	}

	protected override void SetupRelationships()
	{
		SetRelationship( Factions.Player, Disposition.Hostile );
		SetRelationship( Factions.Ally, Disposition.Hostile );
		SetRelationship( Factions.Citizen, Disposition.Hostile );
		// The UESC, the anomalies and the runners fight each other as well.
		foreach ( var other in new[] { Factions.Enemy, Factions.Monster, RunnerCatalog.Faction } )
			if ( other != Faction ) SetRelationship( other, Disposition.Hostile );
	}

	protected override void OnStart()
	{
		base.OnStart();
		home = lastPosition = WorldPosition;
		if ( IsProxy || Info is null ) return;
		Shield = Info.Shield;
		Barrier = Info.Barrier;
		if ( Info.Role == EnemyRole.Turret ) Settle();
		reaction = System.Random.Shared.Float( 0.4f, 0.8f );
		nextSpecial = System.Random.Shared.Float( 2, 5 );
		if ( Info.Clips.Spawn != 0 && Info.Role is EnemyRole.Husk or EnemyRole.Praetorian or EnemyRole.Compiler or EnemyRole.Queen ) Act( Info.Clips.Spawn );
	}

	/// <summary>A turret stands on its springy leg, upright, on the floor below where it was put.</summary>
	void Settle()
	{
		// It never walks, and the walking agent would pull it back to the ground it knows.
		if ( GetComponent<NavMeshAgent>() is { } agent ) agent.Enabled = false;
		WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		SceneTraceResult Look( float from, float to ) => Scene.Trace.Ray( WorldPosition + Vector3.Up * from, WorldPosition + Vector3.Up * to )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "trigger" ).Run();
		foreach ( float from in new[] { 12f, -6f } )
		{
			if ( Look( from, -60 * Metre ) is not { Hit: true, StartedSolid: false } floor ) continue;
			WorldPosition = floor.HitPosition;
			return;
		}
	}

	// ---- senses ----

	void See()
	{
		var seen = Senses?.FindBestTarget();
		visible = false;
		if ( target.IsValid() && !IsLiveTarget( target ) ) target = null;
		// Once in a fight, nobody near slips out of sight just by being behind it.
		if ( !seen.IsValid() && target.IsValid() && Range < 12 && Clear( Eye, AimSpot( target ) ) ) seen = target;
		if ( seen.IsValid() )
		{
			if ( !target.IsValid() )
			{
				sinceSpotted = 0;
				reaction = System.Random.Shared.Float( 0.4f, 0.8f ) * (Info.Commander ? 0.6f : 1f);
				Alert( seen );
			}
			target = seen;
			visible = true;
			sinceSeen = 0;
			lastKnown = seen.WorldPosition;
		}
		else if ( !target.IsValid() && Senses?.Disturbance is { } noise && noise.Source != GameObject && (noise.Position - lastKnown).Length > 60 )
		{
			lastKnown = noise.Position;
			sinceSeen = MathF.Min( sinceSeen, 6 );
			spot = null;
		}
		if ( !visible && sinceSeen > 25 ) target = null;
	}

	/// <summary>Tells the rest of the patrol. Everyone close by joins in, as linked patrols do.</summary>
	void Alert( GameObject who )
	{
		int place = 0;
		foreach ( var mate in Scene.GetAllComponents<MarathonEnemy>() )
		{
			if ( mate.Faction != Faction || mate.dying || mate.WorldPosition.Distance( WorldPosition ) > 45 * Metre ) continue;
			mate.squadPlace = place++;
			if ( mate == this || mate.target.IsValid() ) continue;
			mate.target = who;
			mate.lastKnown = who.WorldPosition;
			mate.sinceSeen = 0.5f;
			mate.sinceSpotted = 0;
			mate.spot = null;
		}
	}

	Vector3 Eye => WorldPosition + Vector3.Up * EyeHeight;
	Vector3 AimSpot( GameObject go ) => CalculateAimPoint( go );
	float Range => target.IsValid() ? WorldPosition.Distance( target.WorldPosition ) / Metre : 999;

	bool Clear( Vector3 from, Vector3 to ) => !Scene.Trace.Ray( from, to ).WithoutTags( "npc", "player", "playercontroller", "trigger" ).Run().Hit;

	// ---- moving ----

	/// <summary>A reachable place, tried a few at a time, that suits best: how far from the target, from which side, and whether it can be seen from there.</summary>
	Vector3? FindSpot( Vector3 around, float near, float far, bool? sight, float side = 0, int tries = 10 )
	{
		if ( Scene.NavMesh is not { IsEnabled: true } nav ) return null;
		Vector3? best = null;
		float bestScore = float.MinValue;
		var toMe = (WorldPosition - around).WithZ( 0 ).Normal;
		if ( toMe.Length < 0.5f ) toMe = Vector3.Random.WithZ( 0 ).Normal;
		for ( int i = 0; i < tries; i++ )
		{
			var direction = Rotation.FromYaw( side + System.Random.Shared.Float( -45, 45 ) ) * toMe;
			var want = around + direction * System.Random.Shared.Float( near, far ) * Metre;
			if ( nav.GetClosestPoint( want, 200 ) is not { } at ) continue;
			float score = -MathF.Abs( at.Distance( WorldPosition ) / Metre ) * 0.6f + System.Random.Shared.Float( 0, 4 );
			float d = at.Distance( around ) / Metre;
			if ( d < near ) score -= (near - d) * 2;
			if ( d > far ) score -= (d - far) * 2;
			if ( sight is { } wanted && Clear( at + Vector3.Up * EyeHeight, around + Vector3.Up * 48 ) != wanted ) score -= 20;
			foreach ( var mate in Scene.GetAllComponents<MarathonEnemy>() )
				if ( mate != this && mate.spot is { } taken && taken.Distance( at ) < 2.5f * Metre ) score -= 8;
			if ( score > bestScore ) { bestScore = score; best = at; }
		}
		return best;
	}

	void Go( Vector3 to, float speed, bool face, float stop = 12 ) =>
		Movement?.MoveTo( to, stop, speed, face && target.IsValid() ? target : null );

	void Hold() => Movement?.Stop();

	/// <summary>Turns on the spot at the rate the game's data gives.</summary>
	void Face( Vector3 at, float dt )
	{
		var to = (at - WorldPosition).WithZ( 0 );
		if ( to.Length < 1 ) return;
		float yaw = WorldRotation.Yaw(), off = MathX.DeltaDegrees( yaw, Rotation.LookAt( to ).Yaw() );
		// Within the turn threshold the body twists instead of stepping round.
		float slack = Moving.Length > 10 ? 5 : Info.Role == EnemyRole.Turret ? 1 : turningIn ? 4 : 30;
		if ( MathF.Abs( off ) < slack ) { turningIn = false; return; }
		turningIn = true;
		float rate = Info.Role switch { EnemyRole.Compiler => 75, EnemyRole.Queen => 125, EnemyRole.Warden or EnemyRole.Praetorian or EnemyRole.Recruit => 120, _ => 210 };
		WorldRotation = Rotation.FromYaw( yaw + Math.Clamp( off, -rate * dt, rate * dt ) );
	}
	bool turningIn;

	// A tick's steps are too small to measure a pace from: these two are the mount's.
	float WalkPace => Info.Role == EnemyRole.Tick ? 50 : Body.WalkSpeed;
	float RunPace => Info.Role == EnemyRole.Tick ? 260 : Body.RunSpeed;
	float SprintPace => Body.SprintSpeed;

	// ---- thinking ----

	protected override void Think()
	{
		if ( dying || Info is null || !Body.IsValid() || !Body.Ready || Movement is null ) return;
		float dt = Time.Delta;
		See();
		Moving = dt > 0 ? Vector3.Lerp( Moving, (WorldPosition - lastPosition) / dt, 0.3f ) : Moving;
		lastPosition = WorldPosition;
		Aiming = false;
		Looking = false;
		Mood = target.IsValid() && sinceSpotted >= reaction ? 2 : target.IsValid() || sinceSeen < 20 ? 1 : 0;

		if ( !busy ) { if ( target.IsValid() && Info.Role is not EnemyRole.Husk ) Face( target.WorldPosition, dt ); return; }

		if ( !target.IsValid() ) { StopCharge(); Wander( dt ); return; }
		Looking = true;
		AimPoint = visible ? AimSpot( target ) : lastKnown + Vector3.Up * 45;
		if ( sinceSpotted < reaction ) { Hold(); Face( target.WorldPosition, dt ); return; }

		switch ( Info.Role )
		{
			case EnemyRole.Recruit: Gunner( dt, 8, 22, 0.8f ); break;
			// An assassin has the shell's active camouflage; the other shells' abilities aren't made.
			case EnemyRole.Runner: if ( Info.Shell == "Assassin" ) Ghost( dt ); else Gunner( dt, 6, 20, 1.2f ); break;
			case EnemyRole.Assault: Gunner( dt, 5, 16, 1f ); break;
			case EnemyRole.Warden: Slam( 6, 90 ); Gunner( dt, 3, 14, 1.4f ); break;
			case EnemyRole.Ghost: Ghost( dt ); break;
			case EnemyRole.Scout: if ( Info.Commander ) Slam( 5, 45 ); Scout( dt ); break;
			case EnemyRole.Grenadier: if ( Lob() ) break; Gunner( dt, 14, 32, 0.8f ); break;
			case EnemyRole.Husk: Chaser( dt, 14, 1.9f, 35 ); break;
			case EnemyRole.Praetorian: Chaser( dt, 22, 3.6f, 80 ); break;
			case EnemyRole.Queen: Queen( dt ); break;
			case EnemyRole.Tick: Tick(); break;
			case EnemyRole.Compiler: Compiler( dt ); break;
			case EnemyRole.Drone: Watch( dt ); break;
			case EnemyRole.Turret: Face( target.WorldPosition, dt ); Shoot(); break;
		}
	}

	void Wander( float dt )
	{
		Cloaked = false;
		if ( sinceSeen < 20 )
		{
			// Something was seen or heard: go and look, gun up.
			Aiming = true;
			AimPoint = lastKnown + Vector3.Up * 45;
			if ( Info.Role != EnemyRole.Turret && WorldPosition.Distance( lastKnown ) > 3 * Metre ) Go( lastKnown, WalkPace, false, 2 * Metre );
			else { Hold(); if ( nextSpot ) { nextSpot = 2; lastKnown += Vector3.Random.WithZ( 0 ) * 200; } Face( lastKnown, dt ); }
			return;
		}
		if ( Info.Role is EnemyRole.Compiler or EnemyRole.Turret ) { Hold(); return; }
		if ( spot is { } at && WorldPosition.Distance( at ) > 40 && !nextSpot ) { Go( at, WalkPace, false ); return; }
		if ( spot is not null ) { spot = null; Hold(); nextSpot = System.Random.Shared.Float( 3, 8 ); return; }
		if ( !nextSpot ) return;
		spot = Scene.NavMesh?.GetRandomPoint( home, 14 * Metre );
		nextSpot = 25;
	}

	/// <summary>
	/// The UESC way of fighting: hold a firing position, shoot in bursts, step aside when hurt, and
	/// have the others of the patrol come in from the sides meanwhile.
	/// </summary>
	void Gunner( float dt, float near, float far, float nerve )
	{
		float side = (squadPlace % 5) switch { 0 => 0, 1 => 50, 2 => -50, 3 => 100, _ => -100 };
		bool shy = Shield <= 0 && Health < MaxHealth * 0.5f && nerve < 1.2f;

		if ( spot is null || nextSpot || !visible && sinceSeen > 1.5f && WorldPosition.Distance( spot.Value ) < 50 )
		{
			spot = shy && sinceHurt < 3 ? FindSpot( target.WorldPosition, near + 4, far + 10, false ) : FindSpot( visible ? target.WorldPosition : lastKnown, near, far, true, side );
			nextSpot = System.Random.Shared.Float( 3, 6 ) / nerve;
		}
		if ( spot is { } at )
		{
			float left = WorldPosition.Distance( at );
			if ( left > 30 ) Go( at, left > 9 * Metre && !visible ? SprintPace : left > 3 * Metre ? RunPace : WalkPace, true );
			else Hold();
		}
		else if ( !visible ) Go( lastKnown, RunPace, true, 3 * Metre );

		Evade();
		if ( MeleeReach( 2.2f, 35 ) ) return;
		Face( target.WorldPosition, dt );
		Shoot();
	}

	/// <summary>Steps aside, with the game's own dodge, when hit.</summary>
	void Evade()
	{
		if ( !nextEvade || sinceHurt > 0.3f || Info.Clips.EvadeLeft == 0 ) return;
		nextEvade = System.Random.Shared.Float( 3, 7 );
		if ( System.Random.Shared.Float() > 0.6f ) return;
		bool left = System.Random.Shared.Int( 0, 1 ) == 0;
		var to = WorldPosition + WorldRotation.Left * (left ? 1 : -1) * 3 * Metre;
		if ( Scene.NavMesh?.GetClosestPoint( to, 60 ) is not { } at ) return;
		float time = Act( left ? Info.Clips.EvadeLeft : Info.Clips.EvadeRight );
		Go( at, at.Distance( WorldPosition ) / MathF.Max( time * 0.7f, 0.2f ), true, 4 );
	}

	/// <summary>Strikes when the target is in arm's reach.</summary>
	bool MeleeReach( float metres, float damage )
	{
		if ( !nextMelee || !visible || Range > metres * Info.Size || Info.Clips.Melee.Length == 0 ) return false;
		var clip = System.Random.Shared.FromArray( Info.Clips.Melee );
		Hold();
		Face( target.WorldPosition, 1 );
		float time = Act( clip );
		nextMelee = time + System.Random.Shared.Float( 0.6f, 1.6f );
		var struck = target;
		Invoke( time * 0.4f, () =>
		{
			if ( dying || !struck.IsValid() || struck.WorldPosition.Distance( WorldPosition ) > metres * 1.3f * Info.Size * Metre ) return;
			Living( struck )?.OnDamage( new DamageInfo
			{
				Damage = damage,
				Attacker = GameObject,
				Weapon = GameObject,
				Origin = Eye,
				Position = struck.WorldPosition + Vector3.Up * 45,
				Impulse = WorldRotation.Forward * damage * 60,
			} );
		} );
		return true;
	}

	void Shoot()
	{
		if ( Stats is null ) return;
		Aiming = sinceSeen < 4;
		float off = MathF.Abs( MathX.DeltaDegrees( WorldRotation.Yaw(), Rotation.LookAt( AimPoint - WorldPosition ).Yaw() ) );
		if ( off > 70 || !nextBurst && shotsLeft <= 0 ) return;
		// Keeps heads down for a moment after losing sight.
		if ( !visible && (sinceSeen > 1.5f || shotsLeft <= 0) ) return;
		if ( shotsLeft <= 0 )
		{
			shotsLeft = Stats.Pellets > 1 ? 2 : Stats.Automatic ? System.Random.Shared.Int( 4, Info.Role is EnemyRole.Grenadier or EnemyRole.Warden ? 12 : 7 ) : System.Random.Shared.Int( 1, 3 );
			shotsFired = 0;
			nextShot = 0.15f;
		}
		if ( !nextShot ) return;
		nextShot = 60f / Stats.Rpm;
		Fire( Info.Role is EnemyRole.Recruit ? 3.2f : Info.Commander ? 1.5f : 2.2f, 0.5f );
		if ( --shotsLeft <= 0 ) nextBurst = System.Random.Shared.Float( 0.7f, 1.6f ) * (Info.Commander ? 0.7f : 1f);
	}

	/// <param name="spread">Half-angle in degrees. Wide at first, closer as the burst goes on.</param>
	/// <param name="scale">Share of the gun's damage to a runner that an enemy's shot does.</param>
	void Fire( float spread, float scale )
	{
		var stats = Stats;
		spread *= MathF.Max( 0.5f, 1 - shotsFired++ * 0.08f );
		// Moving targets are harder to hit.
		if ( target.IsValid() ) spread += MathF.Min( GetVelocity( target ).Length / 200f, 2.5f );
		var from = GunModel.IsValid() && Clear( Eye, GunModel.GetMuzzleTransform().Position ) ? GunModel.GetMuzzleTransform().Position : Eye;
		var ends = new List<Vector3>();
		for ( int i = 0; i < Math.Max( stats.Pellets, 1 ); i++ )
		{
			float s = spread + (stats.Pellets > 1 ? 3f : 0);
			var aim = (Rotation.LookAt( AimPoint - from ) * Rotation.From( System.Random.Shared.Float( -s, s ), System.Random.Shared.Float( -s, s ), 0 )).Forward;
			var hit = Scene.Trace.Ray( from, from + aim * 8000 ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().WithoutTags( "trigger", "playercontroller" ).Run();
			ends.Add( hit.EndPosition );
			if ( !hit.Hit || Living( hit.GameObject ) is not { } hurt ) continue;
			if ( hurt is MarathonEnemy mate && mate.Faction == Faction ) continue;
			hurt.OnDamage( new DamageInfo { Damage = stats.Damage * scale, Attacker = GameObject, Weapon = GameObject, Origin = from, Position = hit.HitPosition, Hitbox = hit.Hitbox, Shape = hit.Shape } );
		}
		EmitStimulus( StimulusKinds.Gunshot, 60 * Metre, 1.5f );
		ShowShot( from, ends.ToArray() );
	}

	/// <summary>Cloaks, comes round behind, shows itself to shoot, and is gone again.</summary>
	void Ghost( float dt )
	{
		if ( nextCloak && !Cloaked && sinceHurt > 1.5f && shotsLeft <= 0 ) { Cloaked = true; spot = null; nextSpecial = System.Random.Shared.Float( 2.5f, 5 ); }
		if ( Cloaked )
		{
			if ( spot is null || nextSpot ) { spot = FindSpot( target.WorldPosition, 5, 11, null, squadPlace % 2 == 0 ? 140 : -140 ); nextSpot = 4; }
			if ( spot is { } at && WorldPosition.Distance( at ) > 60 && !nextSpecial ) { Go( at, RunPace, false ); return; }
			if ( !visible ) { Go( lastKnown, RunPace, false, 5 * Metre ); return; }
			Cloaked = false;
			shotsLeft = 0;
			nextBurst = 0.45f;
			nextCloak = System.Random.Shared.Float( 3, 5 ) * (Info.Commander ? 0.7f : 1f);
			nextSpot = 0;
			return;
		}
		Gunner( dt, 4, 11, 1.3f );
	}

	/// <summary>Far off, still, with a laser on you before the shot.</summary>
	void Scout( float dt )
	{
		if ( spot is null || nextSpot && !Charging || Range < 12 && nextEvade )
		{
			spot = FindSpot( target.WorldPosition, 35, 80, true, squadPlace % 2 == 0 ? 25 : -25, 14 ) ?? FindSpot( target.WorldPosition, 18, 40, true );
			nextSpot = System.Random.Shared.Float( 9, 15 );
			nextEvade = 6;
		}
		bool there = spot is not { } at || WorldPosition.Distance( at ) < 40;
		if ( MeleeReach( 2.2f, 35 ) ) { StopCharge(); return; }
		if ( !there && !(visible && Range > 25 && Charging) )
		{
			StopCharge();
			Go( spot.Value, visible && Range > 15 ? RunPace : SprintPace, visible );
			if ( !visible ) return;
			Aiming = true;
			Face( target.WorldPosition, dt );
			return;
		}
		Hold();
		Face( target.WorldPosition, dt );
		Aiming = true;
		if ( !visible ) { StopCharge(); if ( sinceSeen > 5 ) nextSpot = 0; return; }
		if ( !nextBurst ) return;
		if ( !Charging ) { Charging = true; chargeTime = 0; swayFrom = Vector3.Random * 40; if ( Info.Clips.ChargeFire != 0 ) Over( Info.Clips.ChargeFire ); }
		chargeTime += dt;
		float need = Info.Commander ? 1.1f : 1.5f;
		// The laser settles onto the target, then stops following just before the shot.
		sway = swayFrom * MathF.Max( 0, 1 - chargeTime / (need * 0.8f) );
		if ( chargeTime < need - 0.2f ) locked = AimSpot( target );
		AimPoint = locked + sway;
		if ( chargeTime < need ) return;
		StopCharge();
		shotsFired = 9;
		Fire( 0.1f, 0.6f );
		nextBurst = System.Random.Shared.Float( 1.6f, 2.8f );
		if ( ++volley % 3 == 0 ) nextSpot = 0;
	}
	int volley;
	Vector3 locked;
	void StopCharge() { Charging = false; chargeTime = 0; }

	/// <summary>Drops grenades on wherever the target was last, to get it out of cover.</summary>
	bool Lob()
	{
		if ( !nextSpecial || sinceSeen > 10 ) return false;
		float metres = WorldPosition.Distance( lastKnown ) / Metre;
		if ( metres is < 7 or > 50 ) return false;
		nextSpecial = System.Random.Shared.Float( 6, 9 ) * (Info.Commander ? 0.7f : 1f);
		int count = Info.Commander ? 5 : 3;
		Hold();
		Face( lastKnown, 1 );
		float raised = Act( Info.Clips.Throw );
		for ( int i = 0; i < count; i++ )
			Invoke( raised * (0.32f + 0.3f * i / count), () =>
			{
				if ( dying ) return;
				var from = Body.LeftHandPosition + WorldRotation.Forward * 10;
				var to = lastKnown + Vector3.Random.WithZ( 0 ) * 2.2f * Metre;
				float time = Math.Clamp( from.Distance( to ) / 900f, 0.8f, 2f );
				var speed = (to - from - Vector3.Down * 0.5f * 800 * time * time) / time;
				Launch( "80a972db", from, speed, p => { p.Bounces = true; p.Life = time + 0.9f; p.Damage = 55; p.Radius = 4.5f * Metre; } );
			} );
		return true;
	}

	void Launch( string model, Vector3 from, Vector3 speed, Action<EnemyProjectile> set )
	{
		var go = new GameObject( true, "enemy projectile" );
		go.WorldPosition = from;
		if ( MarathonMount.Current?.GearModel( Convert.ToUInt32( model, 16 ) ) is { IsError: false } m )
		{
			var r = go.Components.Create<ModelRenderer>();
			r.Model = m;
		}
		var p = go.Components.Create<EnemyProjectile>();
		p.Attacker = GameObject;
		p.Target = target;
		p.Velocity = speed;
		set( p );
		go.NetworkSpawn();
	}

	/// <summary>The burst that throws off anyone who gets close to a commander.</summary>
	void Slam( float metres, float damage )
	{
		if ( !nextSpecial || Range > metres || !visible ) return;
		nextSpecial = System.Random.Shared.Float( 7, 11 );
		float time = Info.Clips.Melee.Length > 0 ? Act( Info.Clips.Melee[0] ) : 0.6f;
		Invoke( time * 0.4f, () =>
		{
			if ( dying ) return;
			EnemyProjectile.Blast( Scene, WorldPosition + Vector3.Up * 30, metres * Metre, damage, GameObject, GameObject );
			ShowBlast( WorldPosition + Vector3.Up * 30 );
		} );
	}

	/// <summary>Shambles until it is close or hurt, then charges.</summary>
	void Chaser( float dt, float charge, float reach, float damage )
	{
		bool rush = Range < charge || Health < MaxHealth * 0.6f || sinceHurt < 6;
		if ( MeleeReach( reach, damage ) ) return;
		if ( Range > reach * 0.8f ) Go( visible ? target.WorldPosition : lastKnown, rush ? MathF.Max( SprintPace, RunPace ) : WalkPace, false, reach * 0.6f * Metre );
		else { Hold(); Face( target.WorldPosition, dt ); }
	}

	/// <summary>Closes in and bites; burrows to come up beside whoever keeps away.</summary>
	void Queen( float dt )
	{
		if ( MeleeReach( 5.5f, 60 ) ) return;
		if ( nextSpecial && Range > 14 && sinceSeen < 5 )
		{
			nextSpecial = System.Random.Shared.Float( 9, 14 );
			Hold();
			float down = Act( Info.Clips.Exit );
			Invoke( down, () =>
			{
				if ( dying ) return;
				if ( FindSpot( target.IsValid() ? target.WorldPosition : lastKnown, 6, 10, null, System.Random.Shared.Float( -180, 180 ) ) is { } at ) Warp( at );
				Act( Info.Clips.Spawn );
			} );
			return;
		}
		Go( visible ? target.WorldPosition : lastKnown, Range > 9 ? RunPace : WalkPace, true, 3.5f * Metre );
		Face( target.WorldPosition, dt );
	}

	/// <summary>Has no weapon: keeps the target in view and keeps calling the patrols down on it.</summary>
	void Watch( float dt )
	{
		if ( spot is null || nextSpot ) { spot = FindSpot( target.WorldPosition, 7, 13, true ); nextSpot = System.Random.Shared.Float( 3, 6 ); }
		if ( spot is { } at && WorldPosition.Distance( at ) > 40 ) Go( at, 150, true ); else Hold();
		Face( target.WorldPosition, dt );
		if ( !visible || !nextSpecial ) return;
		nextSpecial = 3;
		Alert( target );
	}

	static bool IsBlast( DamageInfo hit ) => hit.Tags is { } tags && (tags.Has( BlastTag ) || tags.Has( "explosion" ));

	/// <summary>Scuttles straight at whatever comes near and blows itself up.</summary>
	void Tick()
	{
		if ( Range < 1.8f ) { Kill(); return; }
		Go( visible ? target.WorldPosition : lastKnown, RunPace, false, 20 );
	}

	/// <summary>Hangs in the air, blinks from place to place, and sends out orbs that follow you.</summary>
	void Compiler( float dt )
	{
		Hold();
		Face( target.WorldPosition, dt );
		if ( nextSpot && sinceSpotted > 4 )
		{
			nextSpot = System.Random.Shared.Float( 8, 13 );
			float gone = Act( Info.Clips.Exit );
			Invoke( gone, () =>
			{
				if ( dying ) return;
				if ( FindSpot( target.IsValid() ? target.WorldPosition : lastKnown, 9, 22, true, System.Random.Shared.Float( -180, 180 ) ) is { } at ) Warp( at );
				Act( Info.Clips.Land );
			} );
			return;
		}
		if ( !nextBurst || !visible ) return;
		nextBurst = System.Random.Shared.Float( 2.5f, 4 );
		if ( Info.Clips.Casts.Length > 0 ) Over( System.Random.Shared.FromArray( Info.Clips.Casts ) );
		for ( int i = 0; i < 3; i++ )
			Invoke( i * 0.35f, () =>
			{
				if ( dying || !target.IsValid() ) return;
				var from = Body.ChestPosition + Vector3.Random * 12;
				Launch( "80a969eb", from, (AimSpot( target ) - from).Normal * 420, p => { p.Gravity = 0; p.Homing = 1.6f; p.Life = 6; p.Damage = 30; p.Radius = 2 * Metre; } );
			} );
	}

	void Warp( Vector3 at )
	{
		if ( GetComponent<NavMeshAgent>() is { } agent ) agent.SetAgentPosition( at );
		WorldPosition = lastPosition = at;
		Transform.ClearInterpolation();
	}

	// ---- hurting ----

	protected override void OnDamaging( Component.IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		Struck( e.DamageInfo );
		var mate = e.Instigator?.Components.Get<MarathonEnemy>( FindMode.EnabledInSelf | FindMode.InAncestors );
		if ( mate is not null && mate.Faction == Faction && mate != this ) { e.AcceptedDamage = 0; return; }
		if ( BarrierUp && Blocks( e.DamageInfo ) is var share and > 0 ) { HurtBarrier( e, share ); return; }
		float soaked = MathF.Min( Shield, e.AcceptedDamage );
		Shield -= soaked;
		e.AcceptedDamage -= soaked;
		if ( soaked > 0 && Shield <= 0 ) ShowShieldBreak( WorldPosition + Vector3.Up * 1.1f * Metre );
	}

	RealTimeUntil _nextStruck;
	int _struck;

	/// <summary>
	/// Shows where a bullet or blow landed: sparks for robots, squares of light while a shield holds, blood or gel for
	/// the rest. The sound is s&amp;box's own.
	/// </summary>
	void Struck( DamageInfo hit )
	{
		if ( IsBlast( hit ) || hit.Position == default || hit.Attacker == GameObject ) return;
		// A shotgun's pellets all land at once; a few of them are enough.
		if ( _nextStruck ) _struck = 0;
		if ( _struck++ >= 4 ) return;
		_nextStruck = 0.04f;
		ShowStruck( hit.Position, hit.Origin == default ? Vector3.Up : (hit.Origin - hit.Position).Normal, Shield > 0 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowStruck( Vector3 at, Vector3 towards, bool shielded )
	{
		if ( Application.IsDedicatedServer || Info is null ) return;
		var surface = Surface.FindByName( Info.Group.Contains( "UESC" ) ? "metal" : "flesh" );
		if ( surface?.SoundCollection.Bullet is { } sound && sound.IsValid() ) Sound.Play( sound, at );
		HitBurst.Show( Scene, at, towards, shielded ? HitKind.Shield : HitBurst.Of( Info ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowShieldBreak( Vector3 at ) => HitBurst.Show( Scene, at, Vector3.Up, HitKind.Shield, true );

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowDeath( Vector3 at ) => HitBurst.Show( Scene, at, Vector3.Up, HitBurst.Of( Info ), true );

	/// <summary>How hard a hit falls on the barrier: 0 for one that gets past it, more on the weak point.</summary>
	float Blocks( DamageInfo hit )
	{
		if ( Struck( WeakPointTag ) ) return WeakPointDamage;
		if ( Struck( BarrierTag ) ) return 1;
		// A blast strikes no part in particular: the barrier takes the ones that go off in front of it.
		if ( !IsBlast( hit ) || !BarrierBox.IsValid() ) return 0;
		return (hit.Origin - BarrierBox.WorldPosition).Dot( WorldRotation.Forward ) > 0 ? 1 : 0;

		bool Struck( string tag ) => hit.Tags?.Has( tag ) == true || hit.Hitbox?.Tags?.Has( tag ) == true;
	}

	void HurtBarrier( Component.IDamageable.DamageEvent e, float share )
	{
		Barrier = MathF.Max( 0, Barrier - e.AcceptedDamage * share );
		e.AcceptedDamage = 0;
		if ( Info is null ) return;
		if ( share > 1 ) ShowWeakPointHit();
		Notice( e );
		if ( Barrier > 0 || Info.Clips.Staggers.Length == 0 ) return;
		nextKnock = 4;
		Hold();
		Act( System.Random.Shared.FromArray( Info.Clips.Staggers ) );
	}

	/// <summary>Turns on whoever hurt it, if it wasn't fighting yet.</summary>
	void Notice( Component.IDamageable.DamageEvent e )
	{
		if ( !target.IsValid() && e.Instigator.IsValid() && e.Instigator != GameObject && GetDisposition( e.Instigator ) == Disposition.Hostile )
		{
			target = e.Instigator;
			lastKnown = target.WorldPosition;
			sinceSeen = sinceSpotted = 0;
			Alert( target );
		}
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		sinceHurt = 0;
		Cloaked = false;
		if ( Info is null ) return;
		nextCloak = 2;
		Notice( e );
		// A heavy blow knocks it off its feet for a moment; lighter ones only jolt it.
		if ( busy && nextKnock && Info.Clips.Staggers.Length > 0 && e.AcceptedDamage > MaxHealth * 0.3f && Health > 0 )
		{
			nextKnock = 4;
			Hold();
			Act( System.Random.Shared.FromArray( Info.Clips.Staggers ) );
		}
		else if ( busy && nextJolt && Info.Clips.Flinches.Length > 0 && e.AcceptedDamage >= 1 )
		{
			nextJolt = 0.35f;
			Over( System.Random.Shared.FromArray( Info.Clips.Flinches ) );
		}
	}

	void Kill() => (this as Component.IDamageable)?.OnDamage( new DamageInfo { Damage = Health + Shield + 1000, Attacker = GameObject, Weapon = GameObject, Position = WorldPosition } );

	protected override bool BeginDeathSequence( Component.IDamageable.DeathEvent death )
	{
		dying = true;
		Mood = -1;
		Hold();
		Cloaked = Charging = Aiming = Looking = false;
		foreach ( var c in GetComponentsInChildren<Collider>() ) c.Enabled = false;
		foreach ( var c in GetComponentsInChildren<ManualHitbox>() ) c.Enabled = false;
		if ( Info?.Role == EnemyRole.Tick )
		{
			EnemyProjectile.Blast( Scene, WorldPosition + Vector3.Up * 10, 4 * Metre, 60, GameObject, GameObject );
			ShowBlast( WorldPosition + Vector3.Up * 10 );
			ShowDeath( WorldPosition + Vector3.Up * 14 );
			Leave( death, 0.05f );
			return true;
		}
		ShowDeath( WorldPosition + Vector3.Up * 1.1f * Metre );
		uint clip = Info is { Clips.Deaths.Length: > 0 } ? System.Random.Shared.FromArray( Info.Clips.Deaths ) : 0;
		ShowFall( clip );
		Leave( death, (MarathonMount.Current?.Clip( clip )?.Duration ?? 0) + 12 );
		return true;
	}

	/// <summary>
	/// Tells everyone of the death now and removes the body later. FinishDeath does both together, so waiting with it
	/// would hold back the kill feed and the killer's credit for as long as the body lies there.
	/// </summary>
	void Leave( Component.IDamageable.DeathEvent death, float after )
	{
		Invoke( after, GameObject.Destroy );
		OnDeath( death );
		Scene.RunEvent<Component.IDamageable.IEvents>( x => x.OnDied( death ) );
	}

	protected override GameObject CreateRagdoll() => null;

	// ---- showing ----

	/// <summary>Plays a whole-body clip and does nothing else until it is done.</summary>
	float Act( uint clip, bool hold = false )
	{
		if ( clip == 0 || MarathonMount.Current?.Clip( clip ) is not { } c ) return 0;
		busy = c.Duration * 0.92f;
		ShowAction( clip, hold );
		return c.Duration;
	}

	void Over( uint clip ) => ShowAction( clip, false );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowAction( uint clip, bool hold ) => Body?.Play( clip, hold: hold );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFall( uint clip ) => Body?.Die( clip );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowWeakPointHit() => Body?.ShieldStruck();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBlast( Vector3 at ) => EnemyProjectile.Show( at );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot( Vector3 from, Vector3[] ends )
	{
		if ( Application.IsDedicatedServer ) return;
		Body?.Fire();
		if ( GunSounds.For( Info?.Weapon ) is { } sounds ) Audio.MarathonAudio.Post( sounds.Remote != 0 ? sounds.Remote : sounds.Shot, from );
		foreach ( var end in ends ) EnemyTrace.Draw( Scene, from, end, Info?.Role == EnemyRole.Scout ? 1.2f : 0.5f, Info?.Role == EnemyRole.Scout ? 0.35f : 0.07f );
	}

	Vector3 hungAt;
	TimeSince moved;

	/// <summary>Spawned or left in the air, the mover would hold it there for good: physics takes it down instead.</summary>
	void LetFall()
	{
		if ( IsProxy || dying || !IsAirborne || Info?.Role is EnemyRole.Turret or EnemyRole.Drone || WorldPosition.Distance( hungAt ) > 1 ) { hungAt = WorldPosition; moved = 0; return; }
		if ( moved < 0.3f ) return;
		moved = 0;
		Launch( Vector3.Down * 20 );
	}

	LineRenderer laser;
	float cloak;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Body.IsValid() ) return;
		if ( Mood >= 0 )
		{
			Body.Velocity = Moving;
			Body.AimAt = Aiming ? AimPoint : null;
			Body.LookAt = Looking ? AimPoint : null;
			Body.Airborne = IsAirborne;
		}
		LetFall();
		Body.Mood = Mood;
		Body.Shielded = BarrierUp;

		if ( HeadBox.IsValid() ) HeadBox.WorldPosition = Body.HeadPosition;
		if ( ChestBox.IsValid() ) ChestBox.WorldPosition = Body.ChestPosition;
		if ( BarrierBox.IsValid() )
		{
			BarrierBox.WorldTransform = Body.BoneWorld( EnemyShield.Bone );
			BarrierBox.Enabled = BarrierUp;
		}

		// The cloak leaves a faint outline, as the game's does.
		cloak = MathX.Approach( cloak, Cloaked ? 1 : 0, Time.Delta * 2.5f );
		if ( Renderer.IsValid() )
		{
			bool shown = cloak < 0.97f;
			foreach ( var r in Renderer.GameObject.GetComponentsInChildren<ModelRenderer>( true ) ) r.Tint = Color.White.WithAlpha( MathX.Lerp( 1, 0.06f, cloak ) );
			Renderer.RenderType = shown ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		}

		if ( Charging && !laser.IsValid() ) laser = EnemyTrace.Line( Scene, GameObject, new Color( 1f, 0.12f, 0.05f, 0.9f ), 0.25f );
		if ( laser.IsValid() )
		{
			laser.Enabled = Charging;
			if ( Charging )
			{
				var from = GunModel.IsValid() ? GunModel.GetMuzzleTransform().Position : Eye;
				var hit = Scene.Trace.Ray( from, from + (AimPoint - from).Normal * 8000 ).IgnoreGameObjectHierarchy( GameObject ).Run();
				laser.VectorPoints = [from, hit.EndPosition];
			}
		}
	}
}

/// <summary>Bullet streaks and lasers.</summary>
internal static class EnemyTrace
{
	internal static LineRenderer Line( Scene scene, GameObject parent, Color color, float width )
	{
		var go = parent is null ? scene.CreateObject() : new GameObject( parent, true, "line" );
		go.Name = "line";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var line = go.Components.Create<LineRenderer>();
		line.UseVectorPoints = true;
		line.Color = color;
		line.Width = width;
		line.Additive = true;
		line.CastShadows = false;
		return line;
	}

	internal static void Draw( Scene scene, Vector3 from, Vector3 to, float width, float life )
	{
		var line = Line( scene, null, new Color( 1f, 0.75f, 0.35f, 0.8f ), width );
		line.VectorPoints = [from, to];
		line.Invoke( life, line.GameObject.Destroy );
	}
}
