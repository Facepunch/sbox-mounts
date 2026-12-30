using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

// rbgn 0..2 survive wave changes. The fourth slot is a separate generator.
public sealed class HothGun : MountedNpc, Component.IDamageable
{
	const float S = PcMeshes.Scale;
	HothMission mission;
	HothBlasters pool;
	GameObject top;
	HullCollider hull;
	Component target;
	NpcClock clock;
	int counter, sequence;
	float reload, distance = 1800, dot = .5f;
	[Sync( SyncFlags.FromHost )] int SlotId { get; set; }
	[Sync( SyncFlags.FromHost )] int State { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 Facing { get; set; }
	internal override bool CombatReady => mission.IsValid() && mission.Engaged && State is 1 or 2;
	internal int Shots { get; private set; }
	Vector3 Eye => WorldPosition + Vector3.Up * (30*S);

	internal static HothGun Spawn( HothMission mission, int slot )
	{
		var obj = new GameObject( false, $"rbgn {slot}" ) { NetworkMode = NetworkMode.Object };
		obj.WorldTransform = mission.WorldTransform.ToWorld( mission.Level.Battery.Positions[slot].Pose );
		obj.Tags.Add( "npc" );
		obj.Tags.Add( "sote_rebel" );
		var gun = obj.AddComponent<HothGun>();
		gun.mission = mission;
		gun.SlotId = slot + 1;
		gun.Facing = obj.WorldRotation * Vector3.Right;
		gun.State = 1;
		obj.Enabled = true;
		if ( Networking.IsActive && !obj.NetworkSpawn( HothMission.SpawnOptions ) ) { obj.Destroy(); return null; }
		return gun;
	}

	internal void Resume( HothMission owner )
	{
		mission = owner;
		pool = SpeederAssets.Current().BlastersFor( Scene );
		RegisterActor( 30*S );
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Networking.IsHost || !mission.IsValid() ) return;
		MaxHealth = Health = mission.Level.Battery.Positions[SlotId-1].Health;
		pool = SpeederAssets.Current().BlastersFor( Scene );
		Attach();
		RegisterActor( 30*S );
	}

	void Attach()
	{
		if ( SlotId == 0 || State == 0 || Facing.LengthSquared == 0 ) return;
		mission ??= Scene.GetAllComponents<HothMission>().FirstOrDefault();
		if ( !mission.IsValid() || mission.Level?.Battery is not {} bank ) return;
		GameObject Shape( string name, Model model )
		{
			var obj = new GameObject( GameObject, true, name );
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			obj.LocalTransform = new( Vector3.Zero, Rotation.Identity );
			obj.AddComponent<ModelRenderer>().Model = model;
			return obj;
		}
		var pedestal = Shape( "Gun base", bank.Base );
		top = Shape( "Gun turret", bank.Turret );
		hull = pedestal.AddComponent<HullCollider>( false );
		hull.Type = HullCollider.PrimitiveType.Cylinder;
		hull.Radius = bank.Positions[SlotId-1].Radius*S;
		Pose();
		hull.Enabled = true;
	}

	void Pose()
	{
		top.Enabled = State < 3;
		if ( top.Enabled ) top.WorldRotation = Rotation.LookAt( Facing ) * Rotation.FromYaw( -90 );
		float height = (State < 3 ? 30 : 18)*S;
		if ( hull.Height == height ) return;
		hull.Height = height;
		hull.Center = Vector3.Up * (height/2);
	}

	float IDamageable.Health { get => HitPoints; set => HitPoints = value; }
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || State is not (1 or 2) || !float.IsFinite( hit.Damage ) ||
			hit.Damage <= 0 || hit.Attacker == GameObject ) return;
		HitPoints = System.Math.Max( 0, HitPoints - hit.Damage );
	}
	protected override void OnDeath( IDamageable.DeathEvent death ) { }
	protected override void BeginPcDeath()
	{
		State = 3;
		target = null;
		counter = 0;
		Pose();
	}

	// 43EFA0 uses the midpoint of the actor's own vertical interval.
	internal static Vector3 Center( Component actor ) => actor switch
	{
		HothZone zone => zone.Owner.WorldPosition + Vector3.Up * (74*S),
		HothScout or HothGun => actor.WorldPosition + Vector3.Up * (15*S),
		ProbeDroid => actor.WorldPosition - Vector3.Up * (1.25f*S),
		_ => ImperialTargets.Center( actor )
	};

	internal static float Delay( int index ) => index switch
	{
		0 or 6 => .2f, 1 or 5 => .1f, 2 => .3f, 3 => .25f, 4 => .4f, 7 => .32f, _ => .13f
	};

	void Step()
	{
		if ( State == 3 )
		{
			if ( ++counter > 50 ) State = 4;
			return;
		}
		if ( !CombatReady ) { target = null; return; }
		if ( !ImperialTargets.Hostile( target, this ) ) target = null;
		if ( (++counter & 15) == 0 ) target = mission.RebelTarget( this, Eye, target );
		if ( State == 1 && target.IsValid() )
		{
			State = 2;
			counter = sequence = 0;
			reload = Delay( 0 );
		}
		else if ( State == 2 )
		{
			if ( !target.IsValid() || distance > 1800 ) { State = 1; counter = 0; }
			else if ( (reload -= .02f) <= 0 && distance <= 1750 && dot >= .866f )
			{
				sequence = (sequence + 1) % 9;
				reload = Delay( sequence );
				var basis = Rotation.LookAt( Facing ) * Rotation.FromYaw( -90 );
				var muzzle = WorldPosition + basis * new Vector3( -3, 31.5f, 30 ) * S;
				pool.Fire( GameObject, muzzle, Rotation.FromYaw( Game.Random.Float( -2, 2 ) ) * Rotation.LookAt( Facing ), 1, 1 );
				NpcFx.SoundAt( this, 71, muzzle, .25f, 30000 );
				NpcFx.Muzzle( this, muzzle, 1, .2f, true );
				Shots++;
			}
		}
		var goal = -(WorldRotation * Vector3.Left);
		if ( target.IsValid() )
		{
			var delta = Center( target ) + target.WorldRotation * Vector3.Left * (distance * .1f * S) - Eye;
			distance = delta.Length / S;
			if ( distance <= 1800 ) { goal = delta.Normal; dot = goal.Dot( Facing ); }
			else target = null;
		}
		if ( !target.IsValid() ) { distance = 1800; dot = .5f; }
		var right = new Vector3( Facing.y, -Facing.x, 0 );
		Facing = (Facing - right * (Vector3.Cross( Facing, goal ).z * 3 * .02f)).Normal;
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( !top.IsValid() ) { Attach(); if ( !top.IsValid() ) return; }
		if ( Networking.IsHost && pool.IsValid() && State != 4 )
			for ( int n = clock.Steps( Time.Delta ); n > 0; n-- ) Step();
		Pose();
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		if ( pool.IsValid() ) pool.Release();
		pool = null;
		target = null;
		mission = null;
	}
}
