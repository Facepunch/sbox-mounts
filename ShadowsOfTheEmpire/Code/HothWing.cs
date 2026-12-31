using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Spdr 1–3 use route control and never own a Sandbox seat.
public sealed class HothWing : MountedNpc, Component.IDamageable
{
	const float S = PcMeshes.Scale;
	HothMission mission;
	HothWalker leader;
	HothBlasters pool;
	HullCollider hull;
	ModelRenderer visual;
	SpeederAssets assets;
	readonly ModelRenderer[] panels = new ModelRenderer[4];
	[Sync( SyncFlags.FromHost )] int PanelPose { get; set; }
	NpcClock clock;
	RivalRoute route;
	int generation, slot;
	float cooldown, elapsed;
	[Sync( SyncFlags.FromHost )] int State { get; set; }
	internal override bool CombatReady => mission.IsValid() && mission.Engaged &&
		mission.Battle?.Generation == generation && State == 1;
	internal int Pairs { get; private set; }

	internal static HothWing Spawn( HothMission owner, HothWake wake, HothWalker leader )
	{
		var obj = new GameObject( false, $"Spdr {wake.Slot}" ) { NetworkMode = NetworkMode.Object };
		obj.WorldPosition = owner.WorldTransform.PointToWorld( wake.Position * S );
		obj.WorldRotation = owner.WorldRotation * Rotation.FromYaw( wake.Angles.x + 90 );
		obj.Tags.Add( "npc" );
		obj.Tags.Add( "sote_rebel" );
		obj.Tags.Add( "sote_wing" );
		var wing = obj.AddComponent<HothWing>();
		wing.mission = owner;
		wing.leader = leader;
		wing.generation = owner.Battle.Generation;
		wing.slot = wake.Slot;
		wing.State = 1;
		int a = wake.Order;
		wing.route = new RivalRoute { A = a, B = a+1, C = a+2, D = a+3, Scale = -1 };
		wing.Nodes = new Vector4( a, a+1, a+2, a+3 );
		wing.Cursor = new Vector3( 0, -1, 0 );
		obj.Enabled = true;
		if ( Networking.IsActive && !obj.NetworkSpawn( HothMission.SpawnOptions ) ) { obj.Destroy(); return null; }
		return wing;
	}

	[Sync( SyncFlags.FromHost )] Vector4 Nodes { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 Cursor { get; set; }

	internal void Resume( HothMission owner, HothWake entry, HothWalker escort )
	{
		mission = owner;
		generation = owner.Battle.Generation;
		leader = escort;
		slot = entry.Slot;
		route = new RivalRoute { A = (int)Nodes.x, B = (int)Nodes.y, C = (int)Nodes.z, D = (int)Nodes.w,
			Fraction = Cursor.x, Scale = Cursor.y, Choice = (int)Cursor.z };
		pool = assets.BlastersFor( Scene );
		RegisterActor( 0 );
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		assets = SpeederAssets.Current();
		if ( assets?.Hull == null ) return;
		var body = new GameObject( GameObject, true, "Wingman" );
		body.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		body.LocalTransform = new( Vector3.Zero, Rotation.Identity );
		visual = body.AddComponent<ModelRenderer>();
		visual.Model = assets.Body;
		SpeederPanels.Bind( body, assets, panels );
		var shield = new GameObject( GameObject, true, "Wingman collision" );
		shield.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		shield.LocalTransform = new( Vector3.Zero, Rotation.Identity );
		hull = shield.AddComponent<HullCollider>( false );
		hull.Type = HullCollider.PrimitiveType.Cylinder;
		hull.Radius = 6*S;
		hull.Height = 3*S;
		Pose();
		if ( !Networking.IsHost || !mission.IsValid() ) return;
		MaxHealth = Health = 300;
		pool = assets.BlastersFor( Scene );
		RegisterActor( 0 );
	}

	void Pose()
	{
		visual.Enabled = hull.Enabled = State is 1 or 5;
		SpeederPanels.Show( PanelPose, assets.Panels, panels, visual.Enabled );
		if ( !visual.Enabled ) return;
		// 477ACB widens the vertical interval as the speeder banks.
		float roll = Math.Abs( WorldRotation.Angles().roll ) * .05f;
		if ( roll < .1f ) roll = 0;
		hull.WorldRotation = Rotation.Identity;
		hull.Radius = Math.Max( 1, 6 - roll*.5f ) * S;
		hull.Height = 2 * Math.Min( 5.5f, 1.5f + roll ) * S;
	}

	float IDamageable.Health { get => HitPoints; set => HitPoints = value; }
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || State != 1 || !float.IsFinite( hit.Damage ) ||
			hit.Damage <= 0 || hit.Attacker == GameObject ) return;
		HitPoints = Math.Max( 0, HitPoints - hit.Damage );
	}

	protected override void OnDeath( IDamageable.DeathEvent death ) { }
	protected override void BeginPcDeath()
	{
		State = 5;
		elapsed = 0;
	}

	void Crash()
	{
		elapsed += .02f;
		if ( State == 5 )
		{
			WorldPosition += (WorldRotation.Forward * 150 + Vector3.Down * 20) * (.02f*S);
			WorldRotation *= Rotation.FromRoll( 10 );
			var p = mission.WorldTransform.PointToLocal( WorldPosition ) / S;
			var ground = mission.Level.Ground.Height( p.x, p.y, out _, out _ );
			if ( elapsed <= 5 && (ground == -10000 || p.z - ground >= 2) ) return;
			WorldPosition = mission.WorldTransform.PointToWorld( p.WithZ( 1 ) * S );
			State = 4;
			elapsed = 0;
			var flash = WorldPosition + NpcFx.Scatter( 2.5f, 2.5f );
			NpcFx.Emit( this, flash, 1, 0, hoth: true );
			NpcFx.SoundAt( this, 29, flash, Game.Random.Float( .0625f, .1875f ), 32000 );
		}
		else if ( elapsed > 5 )
		{
			State = 6;
			mission.Battle.Retire( generation, HothUnit.Speeder, slot );
			GameObject.Destroy();
		}
	}

	void Fly()
	{
		if ( (route.A & 1) != 0 ) route.Choice = (int)(Game.Random.Float()*2);
		route.Advance( mission.Level.FlightPath, .7f, .02, out var point, out var direction, out var up );
		if ( Networking.IsActive )
		{
			if ( Nodes.w != route.D ) Nodes = new Vector4( route.A, route.B, route.C, route.D );
			Cursor = new Vector3( route.Fraction, route.Scale, route.Choice );
		}
		var frame = mission.WorldTransform;
		if ( leader.IsValid() && !leader.Fallen ) frame = leader.WorldTransform;
		else point += mission.Battle.Current.Center;
		var goal = frame.PointToWorld( point*S );
		var delta = (goal - WorldPosition) / S;
		// 476D0A–476E46. Outside this interval the spline matrix is copied.
		if ( delta.LengthSquared is >= 1600 and <= 16000000 )
		{
			WorldRotation = Rotation.LookAt( delta.Normal );
			WorldPosition += delta.Normal * (183 * .02f * S);
		}
		else
		{
			WorldRotation = frame.Rotation * Rotation.LookAt( direction, up );
			WorldPosition = goal;
		}
	}

	void Fire( float side )
	{
		var muzzle = WorldPosition + WorldRotation * new Vector3( 10, side, 0 ) * S;
		pool.Fire( GameObject, muzzle, WorldRotation, 1, 2 );
		NpcFx.Muzzle( this, muzzle, .75f, .1f, true );
	}

	protected override void OnFixedUpdate()
	{
		if ( !visual.IsValid() ) return;
		if ( assets.Hull == null )
		{
			var next = SpeederAssets.Current();
			if ( next == null ) return;
			assets = next;
			visual.Model = assets.Body;
			SpeederPanels.Bind( visual.GameObject, assets, panels );
			if ( Networking.IsHost && mission.IsValid() )
			{
				if ( pool.IsValid() ) pool.Release();
				pool = assets.BlastersFor( Scene );
			}
		}
		if ( Networking.IsHost && mission.IsValid() && mission.Battle?.Generation == generation )
		{
			for ( int n = clock.Steps( Time.Delta ); n > 0; n-- )
			{
				if ( State is 4 or 5 )
				{
					Crash();
					if ( State == 6 ) return;
					if ( State == 5 ) MovePanels();
					continue;
				}
				if ( !CombatReady ) break;
				if ( cooldown > 0 ) cooldown -= .02f;
				if ( cooldown <= 0 && mission.RebelTarget( this, WorldPosition, null ).IsValid() )
				{
					Fire( 3.5f );
					Fire( -3.5f );
					NpcFx.SoundAt( this, 61, WorldPosition, .25f, 20000 );
					cooldown = .3f;
					Pairs++;
				}
				Fly();
				MovePanels();
			}
		}
		Pose();
	}

	void MovePanels()
	{
		PanelPose = SpeederPanels.Advance( PanelPose, WorldRotation.Angles().roll, default, mission.Battle.InOutro );
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		if ( pool.IsValid() ) pool.Release();
		pool = null;
		assets = null;
		mission = null;
		leader = null;
	}
}
