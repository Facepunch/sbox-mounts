using Sandbox;
using System;
using Rig = ShadowsOfTheEmpire.LevelData.Rig;
using Move = ShadowsOfTheEmpire.LevelData.Move;
using Cue = ShadowsOfTheEmpire.EchoEncounter.Cue;

namespace ShadowsOfTheEmpire;

[Title( "AT-ST" )]
public sealed class EchoWalker : Component
{
	[Property, Sync( SyncFlags.FromHost )] public bool Gall { get; set; }
	[Property] public bool Standalone { get; set; }
	internal WalkerOrders Orders { get; private set; }
	internal bool CombatReady => Standalone || State is not (1 or 10 or 3 or 4) &&
		Encounter.IsValid() && Encounter.CombatPlayer.IsValid();
	TroopBank bank;
	float retryAt;
	float fallSpeed;
	[Sync( SyncFlags.FromHost )] float NetworkFrame { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 NetworkAim { get; set; }
	public EchoEncounter Encounter { get; set; }
	// Keep the authored scene link for loading. Local map roots have no network identity.
	[Property] public EchoEncounter SourceEncounter { get => GameObject.Network.Active ? null : Encounter; set => Encounter = value; }
	public EchoFloor Arena { get; set; }
	[Property] public EchoFloor SourceArena { get => GameObject.Network.Active ? null : Arena; set => Arena = value; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }
	[Sync( SyncFlags.FromHost )] public int State { get; private set; } = 1;
	public int Pairs { get; private set; }
	public int LastZone { get; private set; } = -1;
	const float Scale = PcMeshes.Scale;
	LevelData.Walker source;
	GameObject[] joints;
	HullCollider[] shields;
	Vector3[] angles, previous;
	Vector3 oldPosition, direction;
	Move action;
	float frame, walkPhase, transition, pending, reload, lastY;
	BlastCredit blast;
	int sequence, ticks;
	NpcClock decisionClock;
	bool entered;
	SoundHandle step;
	float deathTime;
	NpcClock destructionClock;
	int wreckTicks;
	NpcFx.Channel crunch;
	NpcFx.Sequence debris;

	void BreakUp( bool settled )
	{
		var point = joints[12].WorldPosition;
		for ( int count = destructionClock.Steps( Time.Delta ); count > 0; --count )
		{
			if ( !settled ) NpcFx.Destruction( this, point, false );
			else if ( ++wreckTicks == 120 )
			{
				debris = new NpcFx.Sequence( false );
				NpcFx.SoundAt( this, 29, point, Game.Random.Float( .25f, .75f ), 32000 );
				continue;
			}
			if ( debris?.Advance( this, point ) == false ) debris = null;
		}
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		BindWalker();
	}

	void BindWalker()
	{
		if ( Standalone )
		{
			bank = TroopBank.Current( walker: true );
			source = bank?.Walker;
			if ( source != null && Networking.IsHost ) Encounter = EchoEncounter.Join( this, bank );
		}
		else if ( !Networking.IsHost ) source = EchoBase.MapWalker( Gall ? 15 : 5 );
		else
		{
			source = EchoBase.MapWalker( Encounter.Level );
			if ( Encounter.Level == 15 ) Health = 1000;
		}
		if ( source == null )
		{
			if ( Standalone && Networking.IsHost ) GameObject.Destroy();
			return;
		}
		var bones = source.Rig.Bones;
		if ( Standalone ) GetComponent<ModelRenderer>().Enabled = false;
		joints = source.Rig.Attach( GameObject, true );
		angles = new Vector3[bones.Length];
		previous = new Vector3[bones.Length];
		shields = new HullCollider[source.Zones.Length];
		for ( int i = 0; i < shields.Length; i++ )
		{
			var z = source.Zones[i];
			var obj = new GameObject( true, $"AT-ST EShd {i}" ) { Parent = GameObject };
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			obj.LocalPosition = z.Base * Scale;
			var zone = obj.AddComponent<EchoZone>();
			zone.Owner = this;
			zone.Index = i;
			var hull = shields[i] = obj.AddComponent<HullCollider>( false );
			hull.Type = HullCollider.PrimitiveType.Cylinder;
			hull.Radius = z.Radius * Scale;
			hull.Height = z.Height * Scale;
			hull.Center = Vector3.Up * (hull.Height / 2);
			hull.Enabled = State is not (3 or 4);
		}
		direction = WorldRotation * Vector3.Left;
		action = State is 3 or 4 ? Move.Die : Move.Attack;
		transition = 0.5f;
		Pose( 0 );
		if ( Standalone && Networking.IsHost )
		{
			Wake();
			Orders = new WalkerOrders( this, source.Zones );
		}
	}

	internal void Wake()
	{
		if ( State != 1 || source == null ) return;
		Health = 500 + 250 * (3 - 1);
		State = 10;
		decisionClock = default;
		ticks = (6 - 3) * 30;
		// 452CA9 checks the authored Boss count. Echo B has one, Gall B has three.
		if ( !Standalone && Encounter.Level == 5 ) Encounter.Music( "12" );
	}

	void GallActivation( in DamageInfo hit )
	{
		// 4631CD..46328A. In the multi-boss arena an unobstructed
		// player hit also sends Mst1. Never accept an NPC as the activator.
		if ( Networking.IsHost && !Standalone && Encounter.IsValid() && Encounter.Level == 15 &&
			State is 1 or 10 && hit.Damage > 0 && float.IsFinite( hit.Damage ) &&
			Encounter.CombatPlayer.IsValid() && hit.Attacker.IsValid() &&
			hit.Attacker.GetComponentInParent<PlayerController>() == Encounter.CombatPlayer )
		{
			var player = Encounter.CombatPlayer;
			var trace = Scene.Trace.Ray( player.WorldPosition, WorldPosition )
				.IgnoreGameObjectHierarchy( player.GameObject ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( State == 1 && !trace.Hit ) Wake();
			else if ( State == 10 ) Change( 0 );
		}
	}

	internal static float ShotDamage( int zone, float raw ) => raw * VehicleCombat.ScoutZone( zone );

	internal void Shot( int zone, in DamageInfo hit )
	{
		GallActivation( hit );
		if ( !Networking.IsHost || State is 1 or 10 or 3 or 4 || Health < 1 ||
			!float.IsFinite( hit.Damage ) || hit.Damage < 0 || hit.Attacker == GameObject ) return;
		bool explosive = ArmorSource.Rocket( hit, shields[zone], VehicleCombat.ScoutRocket( zone ), ref blast, out float rocket );
		if ( explosive ? rocket <= 0 : hit.Damage == 0 ) return;
		Encounter.HitEffect( hit );
		Orders?.Attacked( hit.Attacker );
		BossHud.Hit( this, hit );
		if ( explosive )
		{
			LastZone = zone;
			Health -= rocket;
			if ( Health < 1 ) BeginDeath();
			return;
		}
		float damage = ShotDamage( zone, hit.Damage );
		if ( damage <= pending ) return;
		pending = damage;
		LastZone = zone;
	}

	internal void BeginDeath()
	{
		if ( !Networking.IsHost || State is 3 or 4 ) return;
		pending = Health = 0;
		Orders?.Clear();
		Orders = null;
		enemy = null;
		foreach ( var hull in shields ) hull.Enabled = false;
		Change( 3 );
		step?.Stop();
		step = null;
		var head = joints[12].WorldPosition;
		var blast = head + NpcFx.Scatter( 5, 7.5f ) + Vector3.Up * (7.5f * Scale);
		NpcFx.Emit( this, blast, Game.Random.Float( 10, 20 ), 0 );
		NpcFx.SoundAt( this, 29, blast, Game.Random.Float( .25f, .75f ), 32000 );
		debris = new NpcFx.Sequence( false );
		NpcFx.SoundAt( this, 29, head, Game.Random.Float( .25f, .75f ), 32000 );
		NpcFx.SoundAt( this, 15, head, .5f, 32000 );
	}

	void Change( int next )
	{
		if ( next is not (5 or 7 or 8) )
		{
			step?.Stop();
			step = null;
		}
		State = next;
		ticks = next switch { 0 => 20, 14 => (int)(120 + Encounter.Roll() * 60), _ => 0 };
		Move clip = next switch { 3 => Move.Die, 14 => Move.Attack, _ => Move.Walk };
		if ( clip == action ) return;
		action = clip;
		Array.Copy( angles, previous, angles.Length );
		oldPosition = joints[0].LocalPosition;
		transition = 0;
		frame = walkPhase = 0;
		lastY = 0;
	}

	void Pose( float dt )
	{
		var keys = source.Rig.Clips[action];
		var path = source.Rig.Heights[action];
		// The original forward clock drives root travel. Only the pose runs backwards.
		float amount = 0;
		if ( !Networking.IsHost ) frame = NetworkFrame;
		else
		{
			float gait = Standalone && action == Move.Walk && Orders?.Moving != true ? Orders?.PivotRate ?? 0 : 1;
			float increment = dt * (action == Move.Walk ? 12 * gait : 10);
			amount = Math.Max( 0, increment - Math.Max( 0, 1 - frame ) );
			frame += increment;
		}
		if ( frame > path.Length )
			frame = action == Move.Die ? path.Length : frame - (path.Length - 1);
		float at = Math.Clamp( frame - 1, 0, path.Length - 1 );
		var root = Rig.Blend( path, at );
		float delta = root.y - lastY;
		lastY = root.y;
		if ( delta < 0 ) delta += 18 * Scale;
		bool translate = Networking.IsHost && State is 0 or 7 && delta <= Scale;
		if ( Networking.IsHost && Standalone && action == Move.Walk )
		{
			int direction = translate ? Orders?.Advance( delta ) ?? 0 : 0;
			if ( direction != 0 || Orders?.Moving != true )
				walkPhase = WalkerGait.Step( walkPhase, amount, path.Length - 1, direction < 0 );
			at = walkPhase;
			root = Rig.Blend( path, at );
		}
		else if ( translate && !Standalone ) WorldPosition += WorldRotation * Vector3.Left * delta;
		transition = Math.Min( transition + dt, 0.5f );
		float weight = transition * 2;
		for ( int i = 0; i < joints.Length; i++ )
		{
			var key = Rig.BlendAngles( keys[i], at );
			angles[i] = previous[i] + (key - previous[i]) * weight;
			joints[i].LocalRotation = Rig.Rotate( angles[i] );
		}
		root.y = 0;
		joints[0].LocalPosition = oldPosition + (root - oldPosition) * weight;
	}

	// Sandbox bypass for players who fly or cross without completing Info 4.
	// DATA15 floor 75 is the arena. Floor 74 is the approach. A downward
	// trace keeps intervening floors and the roof from counting as entry.
	bool InGallArena()
	{
		if ( !Arena.IsValid() ) return false;
		var bounds = Arena.GameObject.GetBounds();
		foreach ( var visitor in Scene.GetAllComponents<PlayerController>() )
		{
			var point = visitor.WorldPosition;
			if ( point.x < bounds.Mins.x || point.x > bounds.Maxs.x ||
				point.y < bounds.Mins.y || point.y > bounds.Maxs.y || point.z < bounds.Mins.z - Scale ) continue;
			if ( !EchoEncounter.Living( visitor ) ) continue;
			if ( visitor.GroundObject.IsValid() )
			{
				if ( visitor.GroundObject == Arena.GameObject ) return true;
				continue;
			}
			var hit = Scene.Trace.Ray( point, point.WithZ( bounds.Mins.z - Scale ) )
				.IgnoreGameObjectHierarchy( visitor.GameObject ).WithoutTags( "trigger" ).Run();
			if ( hit.Hit && hit.GameObject == Arena.GameObject ) return true;
		}
		return false;
	}

	bool InEntrance( Vector3 player )
	{
		if ( player.z > source.Ceiling ) return false;
		static float Side( Vector3 a, Vector3 b, Vector3 p ) =>
			(b.x-a.x)*(p.y-a.y) - (b.y-a.y)*(p.x-a.x);
		var v = source.Entrance;
		for ( int i = 0; i < v.Length; i += 3 )
		{
			if ( player.z < v[i].z ) continue;
			float a = Side( v[i], v[i+1], player ), b = Side( v[i+1], v[i+2], player ),
				c = Side( v[i+2], v[i], player );
			if ( (a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0) ) return true;
		}
		return false;
	}

	void Steer( float alignment, bool clear, float distance )
	{
		var p = WorldPosition / Scale;
		if ( State == 14 )
		{
			if ( --ticks <= 0 || (alignment > 0.08715574f && !clear) ) Change( 0 );
			return;
		}
		if ( State == 8 )
		{
			if ( alignment < -0.866f && Encounter.Roll() > 0.98f ) Change( 14 );
			else if ( alignment < 0.08715574f || distance > 40 || !clear ) Change( 0 );
			return;
		}
		bool outside = p.x < source.Min.x || p.x > source.Max.x || p.y < source.Min.y || p.y > source.Max.y;
		if ( State == 0 && outside ) Change( 7 );
		if ( State == 7 )
		{
			var toCenter = ((source.Min + source.Max) * 0.5f - p).WithZ( 0 ).Normal;
			var forward = WorldRotation * Vector3.Left;
			if ( outside && forward.Dot( toCenter ) < 0.7071f )
				WorldRotation = Rotation.FromYaw( Vector3.Cross( forward, toCenter ).z < 0 ? -2 : 2 ) * WorldRotation;
			else if ( !outside ) Change( 0 );
			return;
		}
		if ( --ticks == 0 )
		{
			if ( alignment < -0.866f && Encounter.Roll() > 0.98f && clear ) Change( 14 );
			else ticks = 20;
		}
		else if ( alignment > 0.08715574f && (Math.Abs( frame - 18 ) <= 0.5f || Math.Abs( frame - 36 ) <= 0.5f) )
			Change( 8 );
		else if ( alignment < -0.866f && Encounter.Roll() > 0.98f ) Change( 14 );
	}

	Component enemy;
	void Track( Component enemy, float dt )
	{
		var head = joints[12];
		var origin = head.WorldPosition;
		var center = Orders?.Point ?? ImperialTargets.Center( enemy );
		var aim = center - origin;
		var goal = Orders?.Large == true ? (Orders.TrackingPoint( origin ) - origin).Normal : aim.Normal;
		var forward = WorldRotation * Vector3.Left;
		float dot = forward.Dot( goal );
		var side = new Vector3( direction.y, -direction.x, 0 ).Normal;
		var up = Vector3.Cross( side, direction ).Normal;
		var seek = dot < 0 ? forward : goal;
		float horizontal = direction.x * seek.y - direction.y * seek.x;
		direction = (direction + (up * Math.Clamp( seek.z - direction.z, -2.5f, 2.5f ) - side * horizontal) * (3 * dt)).Normal;
		bool Visible( float height )
		{
			var trace = Scene.Trace.Ray( origin, enemy.WorldPosition + Vector3.Up * height ).IgnoreGameObjectHierarchy( GameObject ).Run();
			return !trace.Hit || ImperialTargets.BelongsTo( trace.GameObject, enemy );
		}
		if ( State == 10 )
		{
			head.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( 90 );
			return;
		}
		bool clear = Standalone || Visible( (center.z - enemy.WorldPosition.z) * 2 ) || Visible( 0 );
		if ( !Standalone )
		{
			int decisions = decisionClock.Steps( dt );
			while ( decisions-- > 0 ) Steer( dot, clear, aim.Length / Scale );
		}
		if ( !Standalone && State is 5 or 7 or 8 )
		{
			if ( step == null || !step.IsPlaying ) step = Encounter.Play( Cue.Step, WorldPosition );
			if ( step != null ) step.Position = WorldPosition;
		}
		head.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( 90 );
		reload -= dt;
		if ( reload > 0 ) return;
		sequence = (sequence + 1) % 22;
		reload = sequence switch { 4 or 13 or 18 => 1.5f, 21 => 1, _ => 0.2f };
		if ( !clear || dot <= 0 || (Standalone && (direction.Dot( goal ) < .995f || aim.Length > 7500)) ) return;
		bool lateral = reload >= 1;
		var firing = direction.EulerAngles;
		if ( !lateral )
		{
			float spread = Orders?.Large == true ? .4f : 1;
			firing.pitch += (Encounter.Roll() * 2 - 1) * spread;
			firing.yaw += (Encounter.Roll() * 2 - 1) * spread;
			if ( !Standalone ) Encounter.Play( Cue.Cannons, origin );
		}
		var basis = Rotation.LookAt( firing.Forward ) * Rotation.FromYaw( -90 );
		bool fired = false;
		for ( int sign = -1; sign <= 1; sign += 2 )
		{
			var offset = lateral ? new Vector3( 3.5f * sign, 1, 0.5f ) : new Vector3( 0.4f * sign, 7, -1 );
			var muzzle = origin + basis * offset * Scale;
			var shot = firing.Forward;
			if ( Orders != null )
			{
				if ( !Orders.Aim( origin, muzzle, direction, out var axis ) ) continue;
				if ( Orders.Large ) shot = (axis + (shot - direction)).Normal;
			}
			Encounter.Fire( GameObject, muzzle, shot, 125, 15 );
			if ( !lateral ) NpcFx.Muzzle( this, muzzle, .2f, .1f );
			fired = true;
		}
		if ( fired )
		{
			if ( Standalone && !lateral ) Encounter.Play( Cue.Cannons, origin );
			Pairs++;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( source == null && !Networking.IsHost && !Standalone ) BindWalker();
		if ( source != null && Networking.IsHost && State == 4 && wreckTicks < 146 ) BreakUp( true );
		if ( State == 3 ) crunch.Update( 17, WorldPosition, .8f, 32000 );
		else crunch.Stop();
		if ( source == null || State == 4 && (Networking.IsHost || action == Move.Die && frame == NetworkFrame) ) return;
		if ( bank is { Retired: true } && Time.Now >= retryAt )
		{
			retryAt = Time.Now + 1;
			var next = TroopBank.Current( walker: true );
			if ( next?.Walker != null && System.Linq.Enumerable.SequenceEqual( source.Zones, next.Walker.Zones ) &&
				source.Rig.Rebind( next.Walker.Rig, joints ) )
			{
				bank = next;
				source = next.Walker;
				Orders?.Rebind( source.Zones );
				if ( Networking.IsHost && Encounter.IsValid() ) Encounter.RefreshShots( next );
			}
		}
		if ( !Networking.IsHost )
		{
			action = State switch { 3 or 4 => Move.Die, 1 or 10 or 14 => Move.Attack, _ => Move.Walk };
			Pose( Time.Delta );
			if ( NetworkAim.LengthSquared > 0 && State is not (3 or 4) )
				joints[12].WorldRotation = Rotation.LookAt( NetworkAim ) * Rotation.FromYaw( 90 );
			foreach ( var shield in shields ) shield.Enabled = State is not (3 or 4);
			return;
		}
		if ( !Encounter.IsValid() ) return;
		if ( Standalone ) EchoEncounter.Gravity( this, true, ref fallSpeed, Time.Delta );
		var player = Encounter.CombatPlayer;
		if ( State == 1 )
		{
			if ( !Standalone && Encounter.Level == 15 && player.IsValid() && InGallArena() ) Wake();
			else if ( source.Trigger >= 0 && !entered && player.IsValid() && InEntrance( player.WorldPosition / Scale ) )
			{
				entered = true;
				Encounter.Controls[source.Trigger].Trigger();
			}
			return;
		}
		if ( pending > 0 )
		{
			Health = Math.Max( 0, Health - VehicleCombat.ScoutTick( ref pending ) );
			if ( Health < 1 )
			{
				BeginDeath();
			}
		}
		bool present = Standalone || player.IsValid();
		if ( !present && State != 3 )
		{
			// A scripted wake finishes on its own clock. Hold movement and
			// acquisition until a player returns. Never block the death relay.
			enemy = null;
			step?.Stop();
			step = null;
			if ( State != 10 ) return;
		}
		if ( Standalone && State is not (3 or 10) )
		{
			Orders ??= new WalkerOrders( this, source.Zones );
			Orders.Think( joints[12].WorldPosition, Time.Delta );
			enemy = Orders.Enemy;
			if ( Orders.Moving || Orders.PivotRate > 0 )
			{
				if ( step == null || !step.IsPlaying ) step = Encounter.Play( Cue.Step, WorldPosition );
				if ( step != null ) step.Position = WorldPosition;
			}
			else { step?.Stop(); step = null; }
		}
		Pose( Time.Delta );
		NetworkFrame = Standalone && action == Move.Walk ? walkPhase + 1 : frame;
		if ( State == 3 )
		{
			deathTime += Time.Delta;
			BreakUp( false );
			if ( deathTime > 9 )
			{
				State = 4;
				if ( Standalone ) GameObject.Destroy();
				else Encounter.Controls[source.Exit].Trigger();
			}
			return;
		}
		bool waking = State == 10;
		if ( !Standalone && present && (!ImperialTargets.Hostile( enemy, this ) || (!waking && reload <= 0)) )
			enemy = ImperialTargets.Nearest( this, joints[12].WorldPosition, Vector3.Zero, -1, float.PositiveInfinity, true, true );
		if ( enemy.IsValid() ) Track( enemy, Time.Delta );
		else if ( Standalone )
		{
			direction = WorldRotation * Vector3.Left;
			joints[12].WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( 90 );
		}
		if ( waking && (ticks -= decisionClock.Steps( Time.Delta )) <= 0 ) Change( 0 );
		NetworkAim = direction;
	}

	protected override void OnDisabled()
	{
		crunch.Stop();
		step?.Stop();
		step = null;
		if ( !Standalone ) return;
		enemy = null;
		Orders?.Clear();
	}

	protected override void OnDestroy()
	{
		crunch.Stop();
		Orders?.Clear();
		Orders = null;
		step?.Stop();
		step = null;
		if ( Standalone && Networking.IsHost && Encounter.IsValid() ) Encounter.MenuWalkers--;
		enemy = null;
		bank = null;
		Encounter = null;
		source = null;
		joints = null;
		shields = null;
		angles = previous = null;
	}
}

public sealed class EchoZone : MountedNpc, Component.IDamageable
{
	internal EchoWalker Owner;
	internal override bool CombatReady => Owner.IsValid() && Owner.CombatReady;
	internal int Index;
	public new float Health => Owner.IsValid() ? Owner.Health : 0;
	protected override void OnStart()
	{
		MaxHealth = 1000;
		if ( Index == 1 && Owner.IsValid() ) RegisterActor( GetComponent<HullCollider>().Center.z );
	}
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( Owner.IsValid() ) Owner.Shot( Index, hit );
	}
}
