using Sandbox;
using System;
using System.Linq;
using static ShadowsOfTheEmpire.LevelData;

namespace ShadowsOfTheEmpire;

public sealed class ScoutLegs : Component, Component.IDamageable
{
	internal HothScout Owner;
	public float Health => Owner.IsValid() ? Owner.Health : 0;
	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( Owner.IsValid() ) Owner.Hit( info, false );
	}
}

public sealed partial class HothScout : MountedNpc, Component.IDamageable
{
	const float S = PcMeshes.Scale;
	const float Tick = .02f;
	HothMission mission;
	HothWalker escort;
	int generation;
	[Sync( SyncFlags.FromHost )] int SlotId { get; set; }
	[Sync( SyncFlags.FromHost )] int State { get; set; }
	[Sync( SyncFlags.FromHost )] float Walk { get; set; }
	[Sync( SyncFlags.FromHost )] float Fall { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 Aim { get; set; }
	ScoutAssets assets;
	HothScoutCombat combat;
	BlastCredit blast;
	HothBlasters blasts;
	HullCollider upper, lower;
	GameObject[] joints;
	GameObject head;
	NpcClock clock;
	[Sync( SyncFlags.FromHost )] int counter { get; set; }
	int sequence;
	float reload, previousY, distance, dot;
	Component target;
	Vector3 Ahead => WorldRotation * Vector3.Left;
	internal override bool CombatReady => mission.IsValid() && mission.Engaged &&
		mission.Battle?.Generation == generation && State is >= 1 and <= 4;

	internal static HothScout Spawn( HothMission owner, HothWake wake, HothWalker escort )
	{
		var obj = new GameObject( false, $"ATST {wake.Slot}" ) { NetworkMode = NetworkMode.Object };
		obj.Tags.Add( "imperial" );
		obj.Tags.Add( "npc" );
		obj.WorldPosition = owner.WorldTransform.PointToWorld( wake.Position * S );
		obj.WorldRotation = owner.WorldRotation * Rotation.FromYaw( wake.Angles.x );
		var actor = obj.AddComponent<HothScout>();
		actor.mission = owner;
		actor.escort = escort;
		actor.generation = owner.Battle.Generation;
		actor.SlotId = wake.Slot + 1;
		actor.Aim = actor.Ahead;
		actor.Change( 2 );
		obj.Enabled = true;
		if ( Networking.IsActive && !obj.NetworkSpawn( HothMission.SpawnOptions ) ) { obj.Destroy(); return null; }
		return actor;
	}

	[Sync( SyncFlags.FromHost )] double Balance { get; set; }
	[Sync( SyncFlags.FromHost )] float Pending { get; set; }
	void SaveDamage()
	{
		if ( !Networking.IsActive ) return;
		if ( Balance != combat.Balance ) Balance = combat.Balance;
		if ( Pending != combat.Pending ) Pending = combat.Pending;
	}

	internal void Resume( HothMission owner, HothWalker leader )
	{
		mission = owner;
		generation = owner.Battle.Generation;
		escort = leader;
		combat = new();
		combat.Wake( 3 );
		combat.Restore( Balance, Pending );
		if ( assets != null ) previousY = Rig.Blend( assets.Body.Heights[Move.Walk], Walk ).y;
		blasts = SpeederAssets.Current().BlastersFor( Scene );
		RegisterActor( 40*S );
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Networking.IsHost || !mission.IsValid() ) return;
		combat = new();
		combat.Wake( 3 );
		MaxHealth = Health = combat.Health;
		SaveDamage();
		blasts = SpeederAssets.Current().BlastersFor( Scene );
		Attach();
		RegisterActor( 40*S );
	}

	void Attach()
	{
		if ( SlotId == 0 || State == 0 || Aim.LengthSquared == 0 ) return;
		mission ??= Scene.GetAllComponents<HothMission>().FirstOrDefault();
		if ( !mission.IsValid() || mission.Level?.Scouts is not {} bank ) return;
		assets = bank;
		joints = bank.Body.Attach( GameObject, true );
		GameObject Part( string name )
		{
			var part = new GameObject( GameObject, true, name );
			part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			return part;
		}
		head = Part( "AT-ST head" );
		head.AddComponent<ModelRenderer>().Model = bank.Head;
		head.LocalScale = Vector3.One * 2.5f;
		upper = Part( "AT-ST upper" ).AddComponent<HullCollider>( false );
		var legs = Part( "AT-ST lower" );
		legs.AddComponent<ScoutLegs>().Owner = this;
		lower = legs.AddComponent<HullCollider>( false );
		Zones();
		Pose();
	}

	// 40AE40. The two shields change during collapse, then remain as wreck collision.
	void Zones()
	{
		void Cylinder( HullCollider hull, float radius, float bottom, float top, float x, float y )
		{
			hull.Type = HullCollider.PrimitiveType.Cylinder;
			hull.Center = new Vector3( x, y, (top + bottom) * .5f ) * S;
			hull.Height = (top - bottom) * S;
			hull.Radius = radius * S;
			hull.Enabled = true;
		}
		if ( State >= 6 )
		{
			Cylinder( upper, 15, 0, 12, 50, 0 );
			Cylinder( lower, 7, 0, 6, 20, 0 );
			return;
		}
		float t = Math.Min( 1, Fall / (Fall < 3.5f ? 9 : 4.5f) );
		float leg = Math.Min( 1, Fall / 4.5f );
		Cylinder( upper, 12, 30*(1-t), 50-38*t, (Fall < 3.5f ? 100 : 50)*t, 0 );
		Cylinder( lower, State == 5 ? 12-4*leg : 8, 0, 30-24*leg, 20*leg, -8 );
	}

	float IDamageable.Health { get => HitPoints; set => HitPoints = value; }
	void IDamageable.OnDamage( in DamageInfo hit ) => Hit( hit, true );
	internal void Hit( in DamageInfo hit, bool high )
	{
		if ( !Networking.IsHost || combat == null || combat.Health <= 0 || hit.Attacker == GameObject ) return;
		if ( State is 0 or 5 or 7 || !float.IsFinite( hit.Damage ) || hit.Damage < 0 ) return;
		int zone = high ? 1 : 5;
		if ( hit.Tags.Has( ArmorSource.Flight ) )
		{
			var binding = assets.Shields[SlotId-1];
			binding.Shot( combat, State, high ? binding.Upper : binding.Lower, hit.Damage );
		}
		else if ( ArmorSource.Rocket( hit, high ? upper : lower, VehicleCombat.ScoutRocket( zone ), ref blast, out float damage ) )
			combat.FootLoss( damage );
		else combat.Queue( zone, hit.Damage );
		SaveDamage();
		if ( combat.Health == HitPoints ) return;
		HitPoints = combat.Health;
	}

	protected override void OnDeath( IDamageable.DeathEvent death ) { }
	protected override void BeginPcDeath()
	{
		target = null;
		State = 5;
		counter = 0;
	}

	void Pose()
	{
		var rig = assets.Body;
		var walk = rig.Clips[Move.Walk];
		var die = rig.Clips[Move.Die];
		float f = Math.Min( Fall * 10, 64 ), blend = Math.Min( Fall * 2, 1 );
		var path = Rig.Blend( rig.Heights[Move.Walk], Walk );
		if ( Fall > 0 ) path += (Rig.Blend( rig.Heights[Move.Die], f ) - path) * blend;
		joints[0].LocalPosition = path.WithY( 0 );
		for ( int i = 0; i < joints.Length; i++ )
		{
			if ( walk[i] == null ) continue;
			var angle = Rig.BlendAngles( walk[i], Walk );
			if ( Fall > 0 && die[i] != null )
				angle += (Rig.BlendAngles( die[i], f ) - angle) * blend;
			joints[i].LocalRotation = Rig.Rotate( angle );
		}
		head.WorldPosition = joints[12].WorldPosition;
		head.WorldRotation = Rotation.LookAt( Aim ) * Rotation.FromYaw( 90 );
	}

	internal static float Rate( int slot ) => slot switch { 0 => 11, 1 => 13, 2 => 12, 3 => 14, _ => 0 };
	internal static float StepDistance( float before, float after ) => after - before + (after < before ? 45*S : 0);

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( assets == null ) { Attach(); if ( assets == null ) return; }
		if ( !Networking.IsHost )
		{
			Pose();
			if ( State >= 5 ) Zones();
			return;
		}
		if ( combat == null || !mission.IsValid() || mission.Battle?.Generation != generation ) return;
		combat.Tick();
		SaveDamage();
		if ( HitPoints != combat.Health ) HitPoints = combat.Health;
		if ( !CombatReady || !ImperialTargets.Hostile( target, this ) ) target = null;
		if ( State < 5 && !CombatReady && !mission.Presenting( generation ) || State == 7 && Fall >= 6.4f ) return;
		for ( int steps = clock.Steps( Time.Delta ); steps > 0; --steps )
		{
			if ( Fall < .5f ) Walk = (Walk + Tick * Rate( SlotId-1 )) % 37;
			if ( State >= 5 )
			{
				Fall += Tick;
				if ( State != 7 && ++counter > (State == 5 ? 50 : 60) )
				{
					counter = 0;
					State++;
					if ( State == 7 ) mission.Battle.Retire( generation, HothUnit.Scout, SlotId-1 );
				}
				Zones();
				Pose();
				if ( State == 7 ) break;
				continue;
			}
			bool fire = Decide();
			float y = Rig.Blend( assets.Body.Heights[Move.Walk], Walk ).y;
			WorldPosition += Ahead * StepDistance( previousY, y );
			previousY = y;
			Steer();
			Pose();
			TrackEnemy();
			if ( fire && ImperialTargets.Hostile( target, this ) ) Shoot();
		}
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		if ( blasts.IsValid() ) blasts.Release();
		blasts = null;
		target = null;
		mission = null;
		escort = null;
		assets = null;
		joints = null;
	}
}
