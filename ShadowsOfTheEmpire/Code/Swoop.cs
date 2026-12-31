using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

public sealed partial class Swoop : Component, Component.IDamageable
{
	const float S = PcMeshes.SwoopScale;
	const float Tick = 1f/60;
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = VehicleCombat.SwoopHealth;
	public float MaxHealth => VehicleCombat.SwoopHealth;
	public float Speed => motion.Speed;
	public float Kick => motion.Kick;
	public bool EnginePlaying => loop?.IsPlaying == true;
	public int Contacts { get; private set; }
	public int Strikes { get; private set; }
	public bool Exploding { get; private set; }
	SwoopMotion motion;
	BaseChair seat;
	PlayerController pilot;
	BoxCollider hull;
	ModelRenderer visual;
	SoundHandle loop;
	SoundEvent engine, accelerate, impact, explosion;
	SwoopAssets assets;
	PilotClock clock;
	Vector3 priorPosition;
	Rotation priorRotation;
	float priorFrame;
	bool havePose;
	float frontVelocity, backVelocity, side, hitTime;
	Vector3 shove;
	VehicleView cameraMode;
	VehicleBailout bailout;
	[Sync( SyncFlags.FromHost )] bool Abandoned { get; set; }
	GameObject footTarget;
	ModelRenderer[] flashes;
	float flashTime;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		assets = SwoopAssets.Current();
		if ( assets == null ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		if ( !Race.IsValid() ) Race = Scene.GetAllComponents<RaceMission>().FirstOrDefault( r => r.Active );
		if ( !Networking.IsHost ) return;
		if ( !PrepareSeat() ) { GameObject.Destroy(); return; }
		if ( Race.IsValid() ) Race.Register( this );
		engine = Snowspeeder.SoundFor( "bikelp2" );
		accelerate = Snowspeeder.SoundFor( "bikeaccel1" );
		impact = Snowspeeder.SoundFor( "bikehit2" );
		explosion = Snowspeeder.SoundFor( "ex-lrg1" );
		ResetDrive();
	}

	// The race snapshots the bike before OnStart. Include the renderer
	// alongside the seat so the guest has a component to bind its model to.
	internal bool PrepareSeat()
	{
		if ( seat.IsValid() ) return true;
		assets ??= SwoopAssets.Current();
		if ( assets?.Rider == null ) return false;
		visual = GetComponent<ModelRenderer>( true ) ?? GameObject.AddComponent<ModelRenderer>();
		visual.Model = assets.Hull;
		hull = GetComponent<BoxCollider>();
		if ( !hull.IsValid() )
		{
			hull = GameObject.AddComponent<BoxCollider>();
			if ( !Race.IsValid() ) WorldPosition += Vector3.Up * (S + assets.Hull.Bounds.Mins.z);
		}
		hull.Center = assets.Hull.Bounds.Center;
		hull.Scale = assets.Hull.Bounds.Size;
		seat = GetComponent<BaseChair>() ?? GameObject.AddComponent<BaseChair>();
		seat.TooltipTitle = "Ride swoop";
		seat.AllowWeapons = false;
		seat.SitPose = BaseChair.AnimatorSitPose.ChairForward;
		GameObject Anchor( string label, Vector3 pos )
		{
			var o = new GameObject( true, label ) { Parent = GameObject };
			o.LocalPosition = pos;
			o.LocalRotation = Rotation.Identity;
			return o;
		}
		// ChairForward pelvis offset measured on the Sandbox citizen rig.
		if ( !seat.SeatPosition.IsValid() ) seat.SeatPosition = Anchor( "Swoop saddle", assets.Rider.Neutral( 1 ).Origin*S + new Vector3( 4.5f,0,-22 ) );
		if ( seat.ExitPoints == null || !seat.ExitPoints.Any() )
			seat.ExitPoints = [Anchor( "Left exit", new Vector3( -24,60,0 ) ),Anchor( "Right exit", new Vector3( -24,-60,0 ) )];
		return true;
	}

	[Sync( SyncFlags.FromHost )] Guid RiderId { get; set; }
	[Sync( SyncFlags.FromHost )] uint Ride { get; set; }
	[Sync( SyncFlags.FromHost )] float RiderFrame { get; set; }
	[Sync( SyncFlags.FromHost )] Vector2 RiderTilt { get; set; }
	Outrider.SeatInput pending;
	PilotInput remote;
	TimeSince sinceInput;

	[Rpc.Host]
	static void Drive( Guid id, uint ride, int keys, float x, float y )
	{
		if ( Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not Swoop bike ||
			!bike.IsValid() || !bike.Active || bike.Health <= 0 || bike.Exploding ||
			!bike.seat.IsValid() || ride != bike.Ride || !float.IsFinite( x ) || !float.IsFinite( y ) ) return;
		var rider = bike.seat.GetOccupant();
		if ( !rider.IsValid() || !rider.IsProxy || rider != bike.pilot || rider.Id != bike.RiderId ||
			Rpc.Caller == null || rider.Network.Owner != Rpc.Caller ) return;
		const PilotKey mask = PilotKey.Z | PilotKey.X | PilotKey.Left | PilotKey.Right | PilotKey.KickLeft | PilotKey.KickRight;
		bike.remote = new( (PilotKey)keys & mask, Math.Clamp( bike.remote.X + x, -16, 16 ),
			Math.Clamp( bike.remote.Y + y, -16, 16 ), false );
		bike.sinceInput = 0;
	}

	internal bool ClearSpawn( Transform pose )
	{
		var center = pose.Position + pose.Rotation * hull.Center;
		var hit = Scene.Trace.Box( hull.Scale, center, center ).Rotated( pose.Rotation )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	void GuestInput()
	{
		if ( !seat.IsValid() ) seat = GetComponent<BaseChair>( true );
		if ( seat.IsValid() ) seat.Enabled = !Abandoned && Health > 0;
		var rider = seat.IsValid() ? seat.GetOccupant() : null;
		if ( !rider.IsValid() || rider.IsProxy )
		{
			if ( pilot != null ) Stop();
			pending.Release();
			return;
		}
		if ( pilot != rider )
		{
			Stop();
			pilot = rider;
			cameraMode.Update( rider, false, false );
		}
		int edges = 0;
		if ( !pending.Ready( rider.Id, RiderId, Ride, ref edges ) ) return;
		var input = PilotFrame.Capture().Map( PilotMode.Swoop, true );
		if ( pending.ShouldSend( Ride, input, 0, 0, 0, Time.NowDouble ) )
			Drive( Id, Ride, (int)input.Keys, input.X, input.Y );
	}

	void ResetDrive()
	{
		if ( Networking.IsHost && Abandoned )
		{
			Abandoned = false;
			if ( seat.IsValid() ) seat.Enabled = true;
		}
		bailout = default;
		motion = new SwoopMotion { FrontLift = 0.5f, RearLift = 0.5f };
		motion.Attitude.Heading = WorldRotation.Yaw();
		clock = default;
		dropPhase = 0;
		parked = false;
		havePose = false;
		airborne = frontVelocity = backVelocity = 0;
		footTarget = null;
	}

	void Stop()
	{
		loop?.Stop();
		loop = null;
		ReleaseRider();
		cameraMode.Release();
		pilot = null;
		remote = default;
		pending.Release();
		ResetDrive();
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( !Networking.IsHost )
		{
			GuestInput();
			// The spawn snapshot may precede the host's rider hierarchy.
			// Bind the received renderer, including replacements on refresh.
			if ( !visual.IsValid() || assets?.Hull == null )
			{
				visual = GetComponent<ModelRenderer>( true );
				if ( assets?.Hull == null ) assets = SwoopAssets.Current();
				if ( visual.IsValid() && assets?.Hull != null ) visual.Model = assets.Hull;
			}
			if ( visual.IsValid() ) visual.Enabled = Health > 0 && RaceState == 0;
			return;
		}
		if ( Race.IsValid() ) return;
		if ( !ReadDriver( out var command ) ) return;
		Simulate( command, Time.Delta );
		EndRaceFrame();
	}

	bool ReadDriver( out PilotInput command )
	{
		command = default;
		if ( !seat.IsValid() ) return false;
		if ( assets?.Rider == null )
		{
			// Menu refresh invalidates the old loader even while a rider is seated.
			assets = SwoopAssets.Current();
			if ( assets == null ) { Stop(); GameObject.Destroy(); return false; }
			visual.Model = assets.Hull;
			hull.Scale = assets.Hull.Bounds.Size;
			hull.Center = assets.Hull.Bounds.Center;
		}
		if ( Exploding || flashes != null )
		{
			flashTime -= Time.Delta;
			if ( flashTime <= 0 || assets?.Explosion == null )
			{
				if ( Exploding ) { GameObject.Destroy(); return false; }
				foreach ( var flash in flashes ) flash.GameObject.Destroy();
				flashes = null;
			}
			else
			foreach ( var flash in flashes )
			{
				flash.Model = assets.Explosion[Math.Min( assets.Explosion.Length-1, (int)(flashTime/0.05f) )];
				if ( Scene.Camera.IsValid() ) flash.WorldRotation = Rotation.LookAt( Scene.Camera.WorldPosition-flash.WorldPosition ) * Rotation.FromYaw( -90 );
			}
			if ( Exploding ) return false;
		}
		if ( Health <= 0 ) { Explode(); return false; }
		var driver = seat.GetOccupant();
		if ( driver != pilot || (!driver.IsValid() && loop != null) )
		{
			bool bail = !driver.IsValid() && pilot != null && RaceState == 0 &&
				(Speed != 0 || airborne > 0 && (frontVelocity != 0 || backVelocity != 0));
			var departure = WorldRotation.Forward*Speed + WorldRotation.Right*(Kick*20) +
				shove*side + Vector3.Up*((frontVelocity+backVelocity)*.5f);
			var drive = motion.Drive;
			float falling = !pilot.IsValid() && driver.IsValid() ? frontVelocity : 0;
			Stop();
			if ( bail )
			{
				motion.Drive = drive;
				side = 0;
				bailout.Begin( departure*S, seat );
				Abandoned = true;
			}
			frontVelocity = backVelocity = falling;
			Ride++;
			RiderId = driver.IsValid() ? driver.Id : Guid.Empty;
			pilot = driver;
			if ( driver.IsValid() && !driver.IsProxy )
			{
				cameraMode.Update( pilot, false, false );
				if ( engine != null ) loop = Sound.Play( engine, WorldPosition );
			}
		}
		if ( Abandoned )
		{
			if ( RaceState == 0 ) Coast();
			return false;
		}
		if ( !pilot.IsValid() && (Race.IsValid() ? RaceState == 0 : side <= 0) )
		{
			Settle();
			return false;
		}
		parked = false;
		if ( pilot.IsValid() )
		{
			if ( !pilot.IsProxy ) command = PilotFrame.Capture().Map( PilotMode.Swoop, true );
			else if ( sinceInput <= .3f ) command = remote;
		}
		remote = remote with { X = 0, Y = 0 };
		return true;
	}

	internal void EndRaceFrame()
	{
		if ( Networking.IsActive )
		{
			RiderFrame = motion.RiderFrame;
			RiderTilt = new Vector2( -motion.Attitude.Pitch, motion.Attitude.Bank+Kick*30 );
		}
		if ( loop != null )
		{
			loop.Position = WorldPosition;
			loop.Pitch = motion.EnginePitch;
		}
	}

	internal void Simulate( PilotInput command, float seconds )
	{
		double ticks = Math.Clamp( seconds, 0, 0.25f ) * 60.0;
		while ( !Exploding && clock.Next( ref ticks, ref command, out var input ) )
		{
			SavePose();
			Move( input );
		}
	}

	void SavePose()
	{
		priorPosition = WorldPosition;
		priorRotation = BikeRotation();
		priorFrame = motion.RiderFrame;
		havePose = pilot.IsValid();
	}

	// Native equivalent of a PC lift probe. Sweep a sphere down at
	// the *advanced* endpoint, then solve along the contact normal.
	// Keep the authored DATA17 triangles on their original solver.
	bool Support( ref Vector3 point, float lift, float fall )
	{
		float radius = 2 * lift * S;
		var from = point + Vector3.Up * (radius * 2 + Math.Max( 0, fall ));
		var sweep = Scene.Trace.Sphere( radius, from, point )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "vehicle", "ragdoll", "trigger", "sote_course" );
		var hit = sweep.Run();
		if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < .5735f ) return false;
		float depth = (hit.EndPosition.z - point.z) * hit.Normal.z;
		if ( depth <= 0 || depth > radius + Math.Max( 0, fall ) ) return false;
		point += hit.Normal * depth;
		return true;
	}

	void NativeCourseSupport( Transform course, ref Vector3 point, float lift, float speed )
	{
		var pos = course.PointToWorld( point * S );
		if ( Support( ref pos, lift, -speed * Tick * S ) ) point = course.PointToLocal( pos ) / S;
	}

	// Empty bikes have no drive ticks. Settle vertically without advancing the race
	// clock, contacts with rivals, pickups or input. Wake when moved or ridden.
	bool parked;
	Vector3 parkedAt;
	double dropPhase;

	void Coast()
	{
		dropPhase += Math.Clamp( Time.Delta, 0, .25f ) * 60.0;
		while ( dropPhase >= 1 )
		{
			dropPhase--;
			var start = WorldPosition;
			bool hit = bailout.Advance( hull, Tick, false );
			if ( Race.IsValid() && Race.World.IsValid() )
			{
				var map = Race.WorldTransform;
				var p = map.PointToLocal( WorldPosition ) / S;
				int region = Race.World.Region( p, Race.Region );
				hit |= p.z <= 1 || Hazard( region, p ) ||
					Race.World.Trace( p, map.PointToLocal( start ) / S, region );
			}
			if ( !hit ) continue;
			if ( Race.IsValid() ) RaceCrash();
			else Explode();
			return;
		}
	}

	void Settle()
	{
		if ( parked && WorldPosition == parkedAt ) return;
		parked = false;
		dropPhase += Math.Clamp( Time.Delta, 0, .25f ) * 60.0;
		if ( dropPhase < 1 ) return;
		var pos = WorldPosition;
		var offset = Rotation.FromYaw( WorldRotation.Yaw() ).Forward * (1.5f*S);
		bool course = Race.IsValid() && Race.World.IsValid();
		var map = course ? Race.WorldTransform : default;
		while ( dropPhase >= 1 )
		{
			dropPhase--;
			frontVelocity -= 9.6f*Tick;
			backVelocity = frontVelocity;
			float fall = -frontVelocity*S*Tick;
			pos.z -= fall;
			var front = pos + offset;
			var rear = pos - offset;
			if ( course )
			{
				var center = map.PointToLocal( pos ) / S;
				int region = Race.World.Region( center, Race.Region );
				var a = map.PointToLocal( front ) / S;
				var b = map.PointToLocal( rear ) / S;
				a.z = b.z = Math.Max( 1, center.z );
				Race.World.Contact( ref a, region, 1 );
				Race.World.Contact( ref b, region, 1 );
				Race.World.Contact( ref a, region, 1 );
				front = map.PointToWorld( a*S );
				rear = map.PointToWorld( b*S );
			}
			Support( ref front, .5f, fall );
			Support( ref rear, .5f, fall );
			float height = Math.Max( front.z, rear.z );
			if ( height <= pos.z + .0001f ) continue;
			pos.z = height;
			parkedAt = pos;
			parked = true;
			dropPhase = frontVelocity = backVelocity = 0;
			break;
		}
		WorldPosition = pos;
	}

	void Move( PilotInput command )
	{
		var start = WorldPosition;
		var yaw = Rotation.FromYaw( motion.Attitude.Heading );
		float before = Speed;
		motion.AdvanceDrive( command, Tick, airborne, -1 );
		if ( before < 0.01f && Speed > 0.01f && accelerate != null )
			Sound.Play( accelerate, start ).Pitch = (0.8f + Game.Random.Float()*0.2f)*0.25f;
		var velocity = yaw.Forward*Speed + yaw.Right*(Kick*20) + shove*side;
		var end = start + velocity*(Tick*S);
		var front = end + yaw.Forward*(1.5f*S);
		var rear = end - yaw.Forward*(1.5f*S);
		frontVelocity -= 9.6f*Tick;
		backVelocity -= 9.6f*Tick;
		front.z += frontVelocity*S*Tick;
		rear.z += backVelocity*S*Tick;
		bool head = Support( ref front, motion.FrontLift, -frontVelocity*S*Tick );
		bool tail = Support( ref rear, motion.RearLift, -backVelocity*S*Tick );
		if ( head ) frontVelocity = 0;
		if ( tail ) backVelocity = 0;
		airborne = head || tail ? 0 : airborne + Tick;
		end = (front + rear)*.5f;
		float slope = MathF.Atan2( front.z-rear.z, 3*S ) * (180/MathF.PI);
		motion.Steer( command, Tick, slope, 0, -1 );
		var rotation = Rotation.FromYaw( motion.Attitude.Heading );
		var center = rotation*hull.Center;
		var trace = Scene.Trace.Box( hull.Scale, start+center, end+center ).Rotated( rotation )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "ragdoll" ).Run();
		// A level hull can drag its long nose on a climb or its tail
		// on descent. Recheck it aligned with the two support heights.
		if ( (head || tail) && (trace.StartedSolid || trace.Hit && trace.Normal.z >= .5735f) )
		{
			rotation = Rotation.LookAt( front - rear, Vector3.Up );
			center = rotation * hull.Center;
			trace = Scene.Trace.Box( hull.Scale, start+center, end+center ).Rotated( rotation )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "ragdoll" ).Run();
		}
		if ( trace.StartedSolid ? !head && !tail : trace.Hit && trace.Normal.z < .5735f )
		{
			var other = trace.GameObject;
			if ( side > 0 && other.IsValid() && !other.GetComponentInParent<Swoop>().IsValid()
				&& !other.Tags.Has( "player" ) && !other.Tags.Has( "npc" ) && trace.Normal.z < 0.5f )
			{
				Explode();
				return;
			}
			if ( Time.Now >= hitTime )
			{
				Contacts++;
				hitTime = Time.Now + 0.25f;
				if ( impact != null ) Sound.Play( impact, start );
				if ( pilot.IsValid() && SwoopImpact.Strike( other, pilot.GameObject, GameObject, trace.HitPosition, velocity*S ) ) Strikes++;
			}
			if ( VehicleWall.Bounce( trace, velocity, 70, MaxHealth, out var reflected, out float damage, planar: true ) )
			{
				WorldPosition = trace.EndPosition - center;
				TakeHit( damage );
				if ( Exploding ) return;
				// Rotate the full signed travel vector, including reverse and kick.
				motion.Attitude.Heading = yaw.Yaw() + reflected.EulerAngles.yaw - velocity.EulerAngles.yaw;
				var turn = Rotation.FromYaw( motion.Attitude.Heading );
				WorldPosition = VehicleWall.Separate( trace, hull, rotation, turn, .01f );
				rotation = turn;
			}
			else
			{
				if ( !trace.StartedSolid ) WorldPosition = trace.EndPosition-center + trace.Normal*0.01f;
				motion.Drive.Coefficient = 0;
			}
		}
		else WorldPosition = end;
		WorldRotation = Rotation.FromYaw( motion.Attitude.Heading );

		side = Math.Max( 0, side - 0.5f*Tick*20 );
		if ( Math.Abs( Kick ) <= 0.2f ) footTarget = null;
		else if ( !footTarget.IsValid() && assets?.Rider != null ) Strike( yaw );
	}

	void Strike( Rotation yaw )
	{
		var dir = Kick > 0 ? yaw.Right : yaw.Left;
		var start = WorldPosition + yaw.Forward*assets.Rider.Neutral( 4 ).Origin.x*S;
		var hit = Scene.Trace.Sphere( S*0.5f, start, start+dir*(2*S) ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return;
		var rival = hit.GameObject.GetComponentInParent<Swoop>();
		if ( rival.IsValid() && rival != this && !rival.Exploding )
		{
			rival.shove = dir;
			rival.side = 2.4f*8;
		}
		else if ( !pilot.IsValid() || !SwoopImpact.Strike( hit.GameObject, pilot.GameObject, GameObject, hit.HitPosition, dir*(Math.Abs( Speed )*S) ) ) return;
		footTarget = hit.GameObject;
		Strikes++;
		if ( impact != null ) Sound.Play( impact, start );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( Race.IsValid() || Exploding || !NpcFx.VehicleDamage( this, Health, hit ) ) return;
		TakeHit( hit.Damage );
	}

	void TakeHit( float damage )
	{
		Health = Math.Max( 0, Health-damage );
		if ( Health == 0 ) Explode();
	}

	void Explode()
	{
		Health = 0;
		Exploding = true;
		Stop();
		if ( seat.IsValid() )
		{
			if ( seat.GetOccupant() is {} rider && rider.IsValid() ) seat.Eject( rider );
			seat.Enabled = false;
		}
		if ( explosion != null ) Sound.Play( explosion, WorldPosition ).Pitch = (0.7f+Game.Random.Float()*0.3f)*0.25f;
		if ( hull.IsValid() ) hull.Enabled = false;
		if ( visual.IsValid() ) visual.Enabled = false;
		StartFlashes();
	}

	void StartFlashes()
	{
		if ( assets?.Explosion == null ) { if ( Exploding ) GameObject.Destroy(); return; }
		flashes = new ModelRenderer[3];
		flashTime = assets.Explosion.Length * 0.05f;
		float Offset() => (Game.Random.Float()-0.5f)*0.5f*S;
		for ( int i = 0; i < flashes.Length; i++ )
		{
			var o = new GameObject( true, "Swoop explosion" ) { Parent = GameObject };
			o.Flags |= GameObjectFlags.NotSaved;
			o.LocalPosition = new Vector3( Offset(),Offset(),Offset() );
			o.LocalScale = Vector3.One * (3+Game.Random.Float());
			flashes[i] = o.AddComponent<ModelRenderer>();
			flashes[i].Model = assets.Explosion[^1];
		}
	}

	Rotation BikeRotation() => Rotation.From( new Angles( -motion.Attitude.Pitch, WorldRotation.Yaw(), motion.Attitude.Bank+Kick*30 ) );

	Transform RenderPose( out float alpha )
	{
		alpha = havePose && pilot.IsValid() ? clock.Fraction : 1;
		var pos = alpha < 1 ? Vector3.Lerp( priorPosition, WorldPosition, alpha ) : WorldPosition;
		var turn = !Networking.IsHost ? Rotation.From( new Angles( RiderTilt.x, WorldRotation.Yaw(), RiderTilt.y ) )
			: alpha < 1 ? Rotation.Slerp( priorRotation, BikeRotation(), alpha ) : BikeRotation();
		return new global::Transform( pos, turn, WorldScale );
	}

	protected override void OnPreRender()
	{
		if ( Exploding || !visual.IsValid() || !visual.SceneObject.IsValid() )
		{
			ReleaseRider();
			return;
		}
		var bike = RenderPose( out var alpha );
		visual.SceneObject.Transform = bike;
		var rider = seat.IsValid() ? seat.GetOccupant() : null;
		if ( rider.IsValid() && assets?.Rider == null )
		{
			assets = SwoopAssets.Current();
			if ( assets != null ) visual.Model = assets.Hull;
		}
		float frame = Networking.IsHost ? priorFrame+(motion.RiderFrame-priorFrame)*alpha : RiderFrame;
		if ( rider.IsValid() && assets?.Rider != null )
			PoseRider( rider, bike, frame >= 1 ? frame : 1.5f );
		else ReleaseRider();
		if ( !pilot.IsValid() || pilot.IsProxy || !Scene.Camera.IsValid() ) return;
		var focus = bike.Position + Vector3.Up*60;
		var ray = Scene.Trace.Sphere( 6, focus, focus - Rotation.FromYaw( bike.Rotation.Yaw() ).Forward*235 + Vector3.Up*50 )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		Scene.Camera.WorldPosition = ray.EndPosition;
		Scene.Camera.WorldRotation = Rotation.LookAt( focus-ray.EndPosition );
		if ( Race.IsValid() && !Race.Finished ) Race.Draw();
	}

	protected override void OnDisabled() => Stop();
	protected override void OnDestroy()
	{
		if ( Race.IsValid() && Networking.IsHost ) Race.Unregister( this );
		loop?.Stop();
		cameraMode.Release();
		ReleaseRider();
		assets = null;
	}
}
