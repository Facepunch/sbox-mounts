using Sandbox;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeActor : Component, Component.IDamageable
{
	[Property, Sync( SyncFlags.FromHost )] public BlakeWorld World { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public string Kind { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int Cell { get; set; }
	[Property] public int Parameter { get; set; }
	[Property] public int Contents { get; set; }
	[Property] public bool ChildSpawn { get; set; }
	[Property] public bool Patrol { get; set; }
	[Property] public bool FixedTurret { get; set; }
	[Property] public bool Ambush { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }
	[Sync( SyncFlags.FromHost )] public string State { get; private set; } = "stand";
	[Sync( SyncFlags.FromHost )] public float Epoch { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CrateTime { get; private set; } = 24;
	[Property, Sync( SyncFlags.FromHost )] public float Yaw { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public Vector3 Position { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Solid { get; private set; } = true;
	BoxCollider box;
	SpriteRenderer image;
	int page = -1, maximum, wounds;
	double recover, egg, next, last, cleanupAt = double.PositiveInfinity;
	internal bool BarrierDamage;
	bool informant, friendly, fighting, exploded, victoryPending;
	float ammo = -1;
	GameObject killer;
	internal bool Shootable => Health > 0 && State is not ("wound" or "dead" or "die") && (Kind != "liquid" || Solid && State != "rise");
	internal bool Catalogue => Cell < 0;
	internal ActorDef Def => ActorData.All[Kind];
	internal Vector3 Center => WorldPosition + Vector3.Up * (Height / 2);
	double Age => (Time.Now - Epoch) * 70d * (Def.Crate ? 24d / CrateTime : 1);
	static int Roll() => Game.Random.Int( 0, 255 );

	protected override void OnDestroy()
	{
		ReleaseIdentity();
		if ( World.IsValid() ) World.Actors.Remove( this );
		ReleaseOutlet();
		killer = null;
		ReleaseTargets();
	}

	void ReleaseTargets()
	{
		route = null;
		nav = null;
		goody = null;
		turretTarget = pending = tracked = heldTarget = retained = retaliation = null;
	}

	protected override void OnStart()
	{
		box = GetComponent<BoxCollider>( true );
		if ( Networking.IsHost )
		{
			// DuplicatorSpawner deserializes map properties before OnStart. Only
			// the host roster can grant ownership of an authored spawn or drop.
			if ( Catalogue || !World.IsValid() || !World.Actors.Contains( this ) )
			{
				Cell = Parameter = Contents = -1;
				Patrol = Ambush = FixedTurret = ChildSpawn = false;
				if ( !box.IsValid() || string.IsNullOrEmpty( Kind ) || !ActorData.All.ContainsKey( Kind ) ) { GameObject.Destroy(); return; }
				World = BlakeWorld.ForInventory( this );
				Yaw = WorldRotation.Yaw();
				WorldRotation = Rotation.Identity;
				if ( !PlaceNpc() ) { GameObject.Destroy(); return; }
				Position = WorldPosition - World.WorldPosition;
				World.Actors.Add( this );
				GameObject.Tags.Add( "removable" );
			}
			if ( restored ) { Present(); return; }
			if ( Patrol ) path = new( Yaw );
			var d = Def;
			maximum = d.Health[World.Skill];
			if ( Kind == "swat" ) wounds = Parameter >= 0 ? Parameter : Game.Random.Int( 0, 1 );
			friendly = d.Friendly;
			informant = friendly && d.InformantChance > 0 && Game.Random.Float( 0, 1 ) < d.InformantChance;
			if ( informant ) maximum = 1;
			if ( !Catalogue && Kind != "goldstern" && !ChildSpawn && SourceOutlet == null )
				World.Stats.Count( Kind, informant, Parameter, Contents );
			if ( !Catalogue && Kind == "goldstern" && World.MapSlot % 15 == 9 ) maximum *= 16;
			Health = maximum;
			State = d.Initial;
			Solid = Kind != "liquid";
			Epoch = Time.Now;
			fighting = State != "stand";
			if ( d.Smart && !Catalogue ) ammo = Kind switch { "rentacop" or "scientist" => 8, "proguard" => 25, _ => -1 };
			if ( d.ShootMode || Kind == "podegg" ) ammo = 30 + Roll() % 60;
			if ( informant ) ammo = 0;
			if ( Kind == "podegg" ) egg = Parameter < 0 ? 300 + Roll() % 20 * 60 : Parameter * 60;
			last = Time.Now - Time.Delta;
		}
		else if ( World.IsValid() ) World.Actors.Add( this );
		if ( World.IsValid() ) Present();
	}

	void Present()
	{
		if ( Catalogue )
		{
			var point = World.WorldPosition + Position;
			if ( WorldPosition != point ) WorldPosition = point;
		}
		else if ( LocalPosition != Position ) LocalPosition = Position;
		if ( box.IsValid() && box.Enabled != Solid ) box.Enabled = Solid;
		if ( Application.IsHeadless ) return;
		if ( !image.IsValid() )
		{
			image = GetComponent<SpriteRenderer>( true ) ?? World.Billboard( GameObject, 56 * Height / 72, Height );
			page = -1;
		}
		if ( !Scene.Camera.IsValid() || !Def.States.TryGetValue( State, out var sequence ) ) return;
		int sprite = sequence.Frames[sequence.Index( Age )].Page;
		if ( sequence.Rotate )
		{
			var delta = (Scene.Camera.WorldPosition - WorldPosition).WithZ( 0 );
			if ( delta.LengthSquared >= 1 ) sprite += ActorSequence.Bucket( Yaw, delta.EulerAngles.yaw );
		}
		if ( sprite == page ) return;
		page = sprite;
		image.Sprite = World.Image( sprite );
	}

	void SetSolid( bool solid )
	{
		Solid = solid;
		if ( box.IsValid() ) box.Enabled = solid;
	}

	void Enter( string state )
	{
		if ( State == state ) return;
		if ( state == "die" ) ReleaseTargets();
		if ( State == "shoot" ) turretTarget = null;
		State = state;
		Epoch = Time.Now;
	}

	void Sound( string name )
	{
		int cue = ActorData.Sound( name );
		if ( cue >= 0 ) World.PlayCue( cue, WorldPosition );
	}

	void Hatch()
	{
		Enter( "die" );
		World.PlayCue( 26, WorldPosition );
		next = Time.Now + .05;
	}

	internal void Trigger()
	{
		switch ( SwitchTarget.Action( Kind, Patrol, State ) )
		{
			case SwitchAction.Hatch: Hatch(); break;
			case SwitchAction.Damage: Hit( new DamageInfo( Health, GameObject, GameObject ) ); break;
			case SwitchAction.Chase:
				fighting = true;
				Enter( "chase" );
				break;
			case SwitchAction.Alert: Alert(); break;
		}
	}

	void Alert()
	{
		if ( fighting ) return;
		pending = null;
		if ( Def.WakeOnSight )
		{
			if ( Parameter <= 0 ) return;
			Health = 0;
			Enter( "die" );
			return;
		}
		fighting = true;
		Sound( Def.Spot );
		Enter( "chase" );
	}

	void IDamageable.OnDamage( in DamageInfo hit ) => Hit( hit );

	internal void Hit( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Shootable || !World.IsValid() ) return;
		var d = Def;
		if ( hit.Weapon.IsValid() && hit.Weapon.GetComponent<BlakeGun>() is { } gun && gun.Rank < d.MinWeapon ) return;
		next = Time.Now + .05;
		if ( Kind == "podegg" )
		{
			if ( Parameter != 255 ) Hatch();
			return;
		}
		float old = Health;
		Health -= hit.Damage * (d.Prop && !fighting ? 2 : 1);
		if ( Health > 0 )
		{
			if ( d.Prop )
			{
				if ( Kind == "generator" && old == maximum ) Enter( "pain" );
				fighting = true;
				return;
			}
			if ( Kind == "swat" && !(hit.Weapon.IsValid() && hit.Weapon.GetComponent<BlakeBarrier>().IsValid()) )
			{
				int mod = maximum / (wounds + 1) + 1;
				if ( (int)(old / mod) != (int)(Health / mod) )
				{
					SetSolid( false );
					ReleaseIdentity();
					recover = Time.Now + (300 + 60 * Game.Random.Int( 0, 19 )) / 70d;
					World.PlayCue( 48, WorldPosition );
					Enter( "wound" );
					return;
				}
			}
			RememberDamage( hit.Attacker );
			if ( !informant && !fighting ) { friendly = false; Alert(); }
			if ( !d.NoPain && d.States.ContainsKey( "pain" ) ) Enter( "pain" );
			return;
		}
		ReleaseOutlet();
		Enter( "die" );
		SetSolid( false );
		var source = KillSource( hit );
		var attacker = source.IsValid() ? source.GetComponentInParent<PlayerController>( true ) : null;
		if ( attacker.IsValid() && !informant && d.Points > 0 )
		{
			var kit = World.Inventory( attacker.Network.Owner ?? Connection.Local );
			int lives = kit.Lives;
			kit.Award( d.Points, attacker.GetComponentInParent<IDamageable>() is { Health: > 0 } );
			if ( lives != kit.Lives ) World.PlayCue( 64 + 41, attacker.WorldPosition );
		}
		if ( !Catalogue ) World.Stats.Killed( Kind, informant, attacker.IsValid() );
		if ( d.Prop )
		{
			if ( d.Crate )
			{
				CrateTime = 24 + (Roll() & 7);
				World.Drop( Contents, WorldPosition );
			}
			else killer = source;
			World.PlayCue( 11, WorldPosition );
			return;
		}
		if ( BlakeWorld.Cleanup ) cleanupAt = Time.Now + 30;
		if ( d.Child == null && !informant ) NotifyDeath( hit, source );
		else ReleaseIdentity();
		if ( !IsValid || !World.IsValid() || GameObject.IsDestroyed ) return;
		if ( Kind == "scientist" )
		{
			int index = Game.Random.Int( 0, 2 );
			World.PlayCue( informant ? index == 0 ? 7 : 38 + index : index == 0 ? 20 : 52 + index, WorldPosition );
		}
		else if ( d.DeathSounds.Length > 0 ) Sound( d.DeathSounds[Game.Random.Int( 0, d.DeathSounds.Length - 1 )] );
		if ( d.Explodes ) World.Blast( this, source, 20, true );
		else if ( Kind == "goldstern" ) World.WarpAway( this, attacker );
		else if ( !Catalogue || BlakeWorld.DeathDrops )
			World.Drop( DeathItem( attacker ), WorldPosition + Vector3.Up * 2, Catalogue );
	}

	int DeathItem( PlayerController player )
	{
		var bag = player.IsValid() ? player.GetComponent<BaseInventoryComponent>() : null;
		int AmmoOrCoin() => ammo == 0 || Roll() < 65 ? 108 : 31;
		bool Missing( int rank ) => bag.IsValid() && !BlakeGun.Find( bag, rank ).IsValid();
		return Kind switch
		{
			"spidermutant" or "breatherbeast" or "cyborgwarrior" or "reptilianwarrior" or "aciddragon" or "mechguardian" => 36,
			"rentacop" => Missing( 1 ) ? 24 : AmmoOrCoin(),
			"proguard" or "swat" => Missing( 2 ) ? 27 : AmmoOrCoin(),
			"scientist" when !informant && ammo != 0 => AmmoOrCoin(),
			"mutanthuman1" => 31,
			"geneticguard" or "gurney" => Missing( 1 ) ? 24 : 31,
			_ => -1
		};
	}

	protected override void OnFixedUpdate()
	{
		if ( Identity.IsValid() && (!World.IsValid() || !Shootable || World.Foreign.Count == 0) ) ReleaseIdentity();
		if ( Networking.IsHost && World.IsValid() && (World.Portable || World.Areas != null) && Time.Now >= next && Def.SourceTick )
		{
			float dt = (float)(Time.Now - last);
			last = Time.Now;
			Think( dt );
		}
	}

	protected override void OnUpdate()
	{
		if ( !World.IsValid() ) return;
		if ( Networking.IsHost && (World.Portable || World.Areas != null) && Time.Now >= next && !Def.SourceTick )
		{
			last = Time.Now;
			next = last + .05;
			Think( .05f );
		}
		if ( IsValid && !GameObject.IsDestroyed ) Present();
	}

	Component turretTarget;
	double turn = 30;
	int fired;

	void StepTurret( ActorSequence row )
	{
		if ( State == "shoot" )
		{
			var p = turretTarget;
			if ( p is not PlayerController player || !SourcePlayer( player ) ) p = fighting ? FindEnemy( false ) : null;
			Burst( row, p );
			return;
		}

		bool found = false;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !SourcePlayer( p ) ) continue;
			int distance = BlakeWorld.Distance( Position, p.WorldPosition - World.WorldPosition );
			if ( !Turret.InArc( distance, (p.WorldPosition - WorldPosition).EulerAngles.yaw - Yaw ) ||
				!World.SourceLine( WorldPosition, p.WorldPosition ) ) continue;
			found = true;
			if ( !Turret.StartsBurst( distance, Roll(), Roll() ) ) continue;
			turretTarget = p;
			fired = -1;
			Enter( "shoot" );
			return;
		}
		if ( !found && !FixedTurret ) Yaw = Turret.Turn( ref turn, .05, (int)Yaw );
	}

	Sphere sphere;

	void StepSphere()
	{
		sphere ??= new Sphere( Kind, Position.x / Tile, Position.y / Tile, World.IsWallAtTile, static n => Game.Random.Int( 0, n - 1 ) );
		int amount = sphere.Step( .05, World.Skill == 0 );
		LocalPosition = Position = new Vector3( (float)(sphere.X * Tile), (float)(sphere.Y * Tile), Position.z );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } target ) continue;
			var p = player.WorldPosition - World.WorldPosition;
			if ( p.x < 0 || p.y < 0 || p.x >= 64 * Tile || p.y >= 64 * Tile || p.z < -4 || p.z >= Height ) continue;
			if ( !sphere.Touches( p.x / Tile, p.y / Tile ) ) continue;
			target.OnDamage( new DamageInfo( amount, GameObject, GameObject ) { Position = player.WorldPosition } );
			if ( !IsValid || !World.IsValid() || Health <= 0 ) return;
			if ( sphere.Zap( Time.Now ) ) World.PlayCue( 25, WorldPosition );
		}
	}

	void Think( float dt )
	{
		if ( !tracked.IsValid() ) tracked = null;
		if ( !heldTarget.IsValid() ) heldTarget = null;
		if ( !pending.IsValid() ) pending = null;
		if ( !retained.IsValid() ) retained = null;
		if ( !retaliation.IsValid() ) retaliation = null;
		if ( !turretTarget.IsValid() ) turretTarget = null;
		if ( Catalogue && !GravityStep( dt ) ) return;
		Relationships();
		var d = Def;
		if ( !Sandbox.Npcs.NpcConVars.Enabled && State is not ("die" or "dead" or "pain") )
		{
			bool fixedProp = d.Prop && (Kind != "podegg" || Parameter == 255);
			next = last + (fixedProp ? 60 : d.SourceTick ? dt : .05);
			return;
		}
		if ( BarrierDamage && State == "chase" && Kind is not ("hangterrot" or "volatiletransport" or
			"electrosphere_h" or "electrosphere_v" or "electrosphere_d") ) return;
		var row = d.States[State];
		double age = Age;
		if ( State == "dead" )
		{
			if ( victoryPending )
			{
				if ( age < 48 ) return;
				victoryPending = false;
				World.GeneratorVictory( killer );
				killer = null;
			}
			if ( Time.Now >= cleanupAt || d.Remove && age >= d.DeadDuration * 70 ) GameObject.Destroy();
			else if ( !d.Remove ) next = cleanupAt;
			return;
		}
		if ( State == "die" )
		{
			if ( Kind == "generator" && row.Index( age ) >= 3 && !exploded )
			{
				exploded = true;
				World.Blast( this, killer, 35 + (Roll() & 15), false );
				if ( !IsValid || !World.IsValid() || GameObject.IsDestroyed ) return;
			}
			if ( age < row.Duration ) return;
			if ( d.Crate ) { GameObject.Destroy(); return; }
			if ( Kind == "podegg" )
			{
				Kind = "pod";
				maximum = Def.Health[World.Skill];
				Health = maximum;
				SetSolid( true );
				fighting = true;
				Enter( "chase" );
				return;
			}
			Enter( "dead" );
			if ( Kind == "generator" )
			{
				// Count at the end of the death sequence, not on the lethal hit.
				victoryPending = !Catalogue;
				foreach ( var other in World.Actors )
					if ( other.IsValid() && other.Kind == Kind && other.Health > 0 )
					{
						victoryPending = false;
						break;
					}
				if ( !victoryPending ) killer = null;
			}
			if ( !Catalogue && d.Child != null ) World.SpawnChild( this, d.Child );
			return;
		}
		if ( Kind is "electrosphere_v" or "electrosphere_h" or "electrosphere_d" )
		{
			StepSphere();
			return;
		}
		if ( State == "pain" )
		{
			if ( age >= row.Duration )
			{
				fired = -1;
				Enter( d.Prop ? "stand" : Kind == "liquid" ? "shoot" : Alive( FindEnemy( false ) ) ? "chase" : "stand" );
			}
			return;
		}
		if ( Kind == "hangterrot" && !Catalogue )
		{
			StepTurret( row );
			return;
		}
		if ( d.Prop )
		{
			if ( Kind != "podegg" || Parameter == 255 ) next = last + 60;
			else if ( World.VisiblePlayer( WorldPosition ) && (egg -= dt * 70) <= 0 ) Hatch();
			return;
		}
		if ( State == "wound" )
		{
			if ( age < row.Duration || Time.Now < recover ) return;
			foreach ( var p in Scene.GetAllComponents<PlayerController>() )
				if ( SourcePlayer( p ) &&
					BlakeWorld.Distance( Position, p.WorldPosition - World.WorldPosition ) <= 1 ) return;
			SetSolid( true );
			Enter( "unwound" );
			Relationships();
			return;
		}
		if ( State == "unwound" )
		{
			if ( age >= row.Duration ) Enter( Alive( FindEnemy( false ) ) ? "chase" : "stand" );
			return;
		}
		if ( Kind != "volatiletransport" && (d.Range > 0 || d.WakeOnSight) && Combat( row, dt ) ) return;
		if ( Patrol )
		{
			PatrolMove( dt );
			if ( Kind != "volatiletransport" ) Enter( "chase" );
		}
		else if ( State == "chase" && Kind != "volatiletransport" ) Enter( "stand" );
	}
}
