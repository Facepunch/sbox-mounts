using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// DATA17 rival without a race slot. The host replaces route nodes with
// grounded passes. Commit the direction before impact so a dodge works.
public sealed class GangRider : MountedNpc, Component.IDamageable
{
	const float S = PcMeshes.SwoopScale;
	MenuActorBank bank;
	ModelRenderer view;
	BoxCollider hull;
	SoundHandle motor;
	MenuPursuit hunt;
	GangRider mate;
	Vector3 home, patrol, pass, sample, drift, avoid;
	float regroup, nextSample, sampled, nextProbe, passUntil, ready, turn, crash, nextHit, recover;
	int role;
	[Sync( SyncFlags.FromHost )] int Bike { get; set; }
	[Sync( SyncFlags.FromHost )] float Drive { get; set; }
	[Sync( SyncFlags.FromHost )] bool Wrecked { get; set; }
	internal override bool CombatReady => hull.IsValid() && Health > 0 && !Wrecked;

	protected override void OnStart()
	{
		if ( !IsGameplay( Scene ) ) return;
		bank = MenuActorBank.Current( "swoop_gang" );
		view = GetComponent<ModelRenderer>();
		if ( !Networking.IsHost ) return;
		if ( bank?.Bikes == null ) { GameObject.Destroy(); return; }
		Bike = Game.Random.Int( 0, bank.Bikes.Length - 1 );
		view.Model = bank.Bikes[Bike];
		hull = GameObject.AddComponent<BoxCollider>( false );
		hull.Scale = view.Model.Bounds.Size;
		hull.Center = view.Model.Bounds.Center;
		hull.Enabled = true;
		WorldPosition += Vector3.Up * 2;
		home = WorldPosition;
		MaxHealth = Health = 25; // Menu enemy only. The rideable swoop keeps its own durability.
		Drive = .11f;
		regroup = Time.Now + Game.Random.Float( 0, .5f );
		RegisterActor( hull.Center.z );
	}

	void Group()
	{
		if ( Time.Now < regroup ) return;
		regroup = Time.Now + .5f;
		int index = 0;
		bool before = true;
		mate = null;
		float best = 4000*4000;
		foreach ( var other in Scene.GetAllComponents<GangRider>() )
		{
			if ( other == this ) { before = false; continue; }
			if ( !other.Active || !other.CombatReady ) continue;
			float distance = (other.WorldPosition - WorldPosition).LengthSquared;
			if ( distance > 4000*4000 ) continue;
			if ( before ) index++;
			if ( distance >= best || !other.hunt.Seen ) continue;
			best = distance;
			mate = other;
		}
		role = index % 4;
	}

	Vector3 Aim( Vector3 heading )
	{
		var at = WorldPosition;
		if ( Time.Now < passUntil ) return pass;
		if ( !hunt.Enemy.IsValid() )
		{
			if ( mate.IsValid() && mate.CombatReady && ImperialTargets.Hostile( mate.hunt.Enemy, this ) )
				return (mate.hunt.Last - at).WithZ( 0 ).Normal;
			if ( (patrol - at).WithZ( 0 ).Length < 400 || patrol == Vector3.Zero )
				patrol = home + Rotation.FromYaw( Game.Random.Float( -180, 180 ) ).Forward * 1400;
			return (patrol - at).WithZ( 0 ).Normal;
		}
		var delta = (hunt.Last - at).WithZ( 0 );
		float distance = delta.Length;
		if ( Time.Now >= nextSample )
		{
			if ( sampled > 0 ) drift = (hunt.Last - sample).WithZ( 0 ) / (Time.Now - sampled);
			sample = hunt.Last;
			sampled = Time.Now;
			nextSample = Time.Now + .25f;
		}
		var desired = delta + drift * Math.Min( role == 3 ? 1 : .6f, distance / (Drive*280*S) );
		if ( role is 1 or 2 && distance > 700 )
			desired += delta.Normal.Cross( Vector3.Up ) * (role == 1 ? 350 : -350);
		if ( Time.Now < ready ) return heading;
		if ( Time.Now >= recover && distance < 470 && heading.Dot( desired.Normal ) > .95f )
		{
			pass = desired.Normal;
			passUntil = Time.Now + .55f;
			ready = passUntil + .3f + role * .15f;
		}
		return desired.Normal;
	}

	void Probe( Vector3 forward, Vector3 left )
	{
		if ( Time.Now < nextProbe ) return;
		nextProbe = Time.Now + .1f;
		avoid = Vector3.Zero;
		var start = WorldPosition + Vector3.Up * 26;
		var hit = Scene.Trace.Sphere( 18, start, start + forward * (Drive*280*S*.32f + 100) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "ragdoll" ).Run();
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return;
		if ( hit.GameObject.GetComponentInParent<IDamageable>() is Component actor && ImperialTargets.Hostile( actor, this ) ) return;
		avoid = left.Dot( hit.Normal ) >= 0 ? left : -left;
	}

	void Recover( Vector3 forward, float dt )
	{
		// Commit to clearing a blocked approach instead of immediately
		// turning back toward the same wall, teammate or unsupported edge.
		if ( Time.Now >= recover )
		{
			pass = -forward;
			recover = Time.Now + 1.2f;
		}
		WorldRotation = Rotation.FromYaw( forward.EulerAngles.yaw + 150*dt );
		passUntil = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !view.IsValid() ) return;
		if ( Wrecked ) { if ( Time.Now >= crash ) GameObject.Destroy(); return; }
		float dt = Time.Delta;
		var forward = WorldRotation.Forward.WithZ( 0 ).Normal;
		var prior = hunt.Enemy;
		Group();
		hunt.Update( this, WorldPosition + Vector3.Up * 30, mate.IsValid() && mate.CombatReady ? mate.hunt.Enemy : null, 5*S );
		if ( prior != hunt.Enemy )
		{
			sampled = nextSample = passUntil = 0;
			drift = Vector3.Zero;
			ready = Time.Now + role*.15f;
		}
		var desired = Aim( forward );
		if ( Time.Now < recover ) desired = pass;
		Probe( forward, Vector3.Up.Cross( forward ) );
		if ( avoid.LengthSquared > 0 && Time.Now >= recover ) desired = avoid;
		float angle = (desired.EulerAngles.yaw - forward.EulerAngles.yaw + 540) % 360 - 180;
		float rate = Math.Clamp( angle, -150*dt, 150*dt );
		turn += (Math.Clamp( -angle, -30, 30 ) - turn) * Math.Min( 1, 12*dt );
		var rot = Rotation.FromYaw( forward.EulerAngles.yaw + rate );
		forward = rot.Forward;
		float pace = hunt.Enemy.IsValid() ? RaceRivals.Pace( WorldPosition/S, forward, hunt.Last/S, drift.Normal, drift.Length/(280*S) ) : .11f;
		if ( Time.Now >= passUntil ) Drive = Math.Clamp( pace, .11f, .45f );
		var velocity = forward * (Drive*280);
		var next = WorldPosition + velocity * (S*dt);
		var floor = Scene.Trace.Ray( next + Vector3.Up*64, next - Vector3.Up*110 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "vehicle", "ragdoll", "trigger" ).Run();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .6f )
		{
			Recover( forward, dt );
			return;
		}
		next = next.WithZ( floor.EndPosition.z + 2 - view.Model.Bounds.Mins.z );
		var center = rot * hull.Center;
		// Leave room below the sweep for a rising deck. The ground ray
		// owns support, while the upper hull still blocks walls and actors.
		var clearance = Vector3.Up * Math.Min( hull.Scale.z * .4f, hull.Scale.x * .15f );
		var trace = Scene.Trace.Box( hull.Scale - clearance, WorldPosition + center + clearance*.5f, next + center + clearance*.5f ).Rotated( rot )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "ragdoll" ).Run();
		if ( trace.Hit || trace.StartedSolid )
		{
			if ( VehicleWall.Bounce( trace, velocity, 70, MaxHealth, out var bounce, out float loss, planar: true ) )
			{
				Health = Math.Max( 0, Health - loss );
				forward = bounce.Normal;
				WorldPosition = VehicleWall.Separate( trace, hull, rot, Rotation.LookAt( forward ), .01f ) - clearance*.5f;
				passUntil = 0;
			}
			else
			{
				var other = trace.GameObject;
				var receiver = other.IsValid() ? other.GetComponentInParent<IDamageable>() as Component : null;
				if ( receiver is PalaceGladiatorZone zone ) receiver = zone.Boss;
				if ( !ImperialTargets.Hostile( receiver, this ) && !ImperialTargets.Ignored( receiver ) )
				{
					Recover( forward, dt );
					return;
				}
				if ( Time.Now >= nextHit && !ImperialTargets.Ignored( receiver ) )
				{
					nextHit = Time.Now + .8f;
					float inward = Math.Clamp( -forward.Dot( trace.Normal ), 0, 1 );
					var impulse = velocity * (S*inward);
					// A rejected player or stock NPC hit (including an existing
					// knockdown) is final. Only vehicles and mounted actors
					// use the damage-only path.
					if ( inward > 0 && receiver is (MountedNpc or Swoop or Outrider or Snowspeeder) )
						((IDamageable)receiver).OnDamage( new DamageInfo( 100*Math.Min( 1, impulse.Length/(70*S) ), GameObject, GameObject )
							{ Position = trace.HitPosition, Origin = WorldPosition, Impulse = impulse } );
					else if ( inward > 0 ) SwoopImpact.Strike( other, GameObject, GameObject, trace.HitPosition, impulse );
					NpcFx.SoundAt( this, 1, WorldPosition, .2f, 25000 );
				}
				WorldPosition = next;
			}
		}
		else WorldPosition = next;
		WorldRotation = Rotation.LookAt( forward ) * Rotation.FromRoll( turn );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !CombatReady || hit.Attacker == GameObject ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;
		NpcFx.SurfaceHit( this, hit );
		HitPoints = Math.Max( 0, HitPoints - hit.Damage );
	}

	protected override void BeginPcDeath()
	{
		if ( Wrecked ) return;
		Wrecked = true;
		crash = Time.Now + .5f;
		hull.Enabled = false;
		hunt = default;
		mate = null;
		NpcFx.SoundAt( this, 74, WorldPosition, .25f, 32700 );
		NpcFx.SoundAt( this, 29, WorldPosition, .22f, 32000 );
	}

	float flash;
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !view.IsValid() ) return;
		if ( bank?.Bikes == null ) bank = MenuActorBank.Current( "swoop_gang" );
		if ( bank == null ) return;
		if ( Wrecked )
		{
			motor?.Stop();
			motor = null;
			flash += Time.Delta;
			var frames = SwoopAssets.Current()?.Explosion;
			if ( frames == null || flash >= .4f ) { view.Enabled = false; return; }
			view.Model = frames[Math.Min( 7, (int)((.4f-flash)/.05f) )];
			view.LocalScale = new Vector3( 3.5f );
			if ( Scene.Camera.IsValid() ) WorldRotation = Rotation.LookAt( Scene.Camera.WorldPosition - WorldPosition ) * Rotation.FromYaw( -90 );
			return;
		}
		if ( view.Model != bank.Bikes[Bike] ) view.Model = bank.Bikes[Bike];
		if ( bank.Motor == null || !Scene.Camera.IsValid() ) return;
		if ( motor?.IsPlaying != true ) motor = Sound.Play( bank.Motor, WorldPosition );
		if ( motor == null ) return;
		motor.Position = WorldPosition;
		float dot = WorldRotation.Forward.Dot( (WorldPosition - Scene.Camera.WorldPosition).Normal );
		motor.Pitch = ((Drive - .225f)*.2f + 1.8f - dot*.5f)*.25f;
	}

	protected override void OnDisabled()
	{
		motor?.Stop();
		motor = null;
		mate = null;
		hunt = default;
		base.OnDisabled();
	}
}
