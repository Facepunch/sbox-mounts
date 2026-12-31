using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

// DATA30 flight. The second station shares the ship's weapons and magazine.
// The host owns movement and contacts. Clients only submit their seated input.
public sealed partial class Outrider : Component, Component.IDamageable, Component.IPressable
{
	const float S = PcMeshes.Scale;
	internal SkyMission Mission;
	bool Chase => Mission.IsValid() && Mission.Level == 29;
	[Property] public BaseChair Cockpit { get; set; }
	[Property] public BaseChair Gunner { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = VehicleCombat.OutriderHealth;
	public float MaxHealth => VehicleCombat.OutriderHealth;
	[Sync( SyncFlags.FromHost )] public bool Landed { get; private set; } = true;
	[Sync( SyncFlags.FromHost )] public bool Landing { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Turret { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Speed { get; private set; }
	[Sync( SyncFlags.FromHost )] public Angles Aim { get; private set; }
	[Sync( SyncFlags.FromHost )] public Angles View { get; private set; }
	public int Contacts { get; private set; }
	public bool EnginePlaying => motor?.IsPlaying == true;
	OutriderAssets assets;
	BoxCollider hull;
	ModelRenderer body, top, bottom, glow;
	SoundEvent engine, gun, missile, hit, burst, beep, empty, off;
	SoundHandle motor;
	VehicleView cameraMode;
	VehicleBailout bailout;
	[Sync( SyncFlags.FromHost )] bool Abandoned { get; set; }
	CabinOccupant pilotBody, gunnerBody;
	PlayerController driver, operatorSeat;
	SpeederView look;
	TurretAim aim;
	[Sync( SyncFlags.FromHost )] float Gain { get; set; }
	float yaw, pitch, bank, lift, sincePilot, sinceGun;
	PilotInput controls, sight;
	PilotClock clock;
	Angles priorAim;
	bool haveAim;
	bool forwardMissile, turretMissile, lifting;
	const float Tick = 1f / 60;
	const float Pad = .5f;

	BaseChair Available( IPressable.Event e )
	{
		if ( !e.Source.IsValid() || e.Source.GetComponentInParent<BaseChair>().IsValid() ||
			!Cockpit.IsValid() || !Gunner.IsValid() || Health <= 0 || !Cockpit.Enabled ) return null;
		if ( Cockpit.IsOccupied ) return Gunner.IsOccupied ? null : Gunner;
		if ( Mission.IsValid() && !Mission.IsAssigned( this, e.Source.GetComponentInParent<PlayerController>() ) ) return null;
		return Cockpit;
	}
	public bool CanPress( IPressable.Event e ) => Available(e)?.CanPress( e ) == true;
	public bool Press( IPressable.Event e ) => Available(e)?.Press( e ) == true;
	public IPressable.Tooltip? GetTooltip( IPressable.Event e ) => Available(e)?.GetTooltip( e );

	ModelRenderer Visual( string name, Model model, Vector3 at )
	{
		var o = new GameObject( GameObject,true,name );
		o.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		o.LocalPosition = at;
		o.LocalRotation = Rotation.Identity;
		var render = o.AddComponent<ModelRenderer>();
		render.Model = model;
		return render;
	}

	bool Bind()
	{
		assets = OutriderAssets.Current();
		if ( assets == null ) return false;
		if ( !body.IsValid() )
		{
			body = Visual( "Outrider hull", assets.Hull, default );
			top = Visual( "Dorsal cannon", assets.Gun, assets.Top );
			bottom = Visual( "Ventral cannon", assets.Gun, assets.Bottom );
		}
		if ( !glow.IsValid() ) glow = Visual( "Outrider engine glow", assets.Glow, default );
		glow.Model = assets.Glow;
		body.Model = assets.Hull;
		top.Model = bottom.Model = assets.Gun;
		bottom.LocalRotation = Rotation.FromRoll( 180 );
		engine = Snowspeeder.SoundFor( "falcfly" );
		gun = Snowspeeder.SoundFor( "outgun1" );
		missile = Snowspeeder.SoundFor( "proton1" );
		hit = Snowspeeder.SoundFor( "bikehit2" );
		burst = Snowspeeder.SoundFor( "ex-lrg1" );
		beep = Snowspeeder.SoundFor( "beeps" );
		empty = Snowspeeder.SoundFor( "lever1" );
		off = Snowspeeder.SoundFor( "falcoff" );
		return true;
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		if ( (Networking.IsHost && (!Cockpit.IsValid() || !Gunner.IsValid())) || !Bind() )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		hull = GetComponent<BoxCollider>();
		if ( !Networking.IsHost ) return;
		if ( Mission.IsValid() )
		{
			Landed = false;
			Speed = Mission.StartSpeed;
			pitch = -WorldRotation.Angles().pitch;
			bank = WorldRotation.Angles().roll;
		}
		else WorldPosition += Vector3.Up * Pad;
		yaw = WorldRotation.Yaw();
		View = new Angles( 0,yaw,0 );
	}

	// A new occupant invalidates only that seat's input, even on same-player re-entry.
	[Sync( SyncFlags.FromHost )] uint PilotSession { get; set; }
	[Sync( SyncFlags.FromHost )] uint GunnerSession { get; set; }

	[Sync( SyncFlags.FromHost )] Guid PilotId { get; set; }
	[Sync( SyncFlags.FromHost )] Guid GunnerId { get; set; }

	// Chair parenting and host confirmation may arrive in different updates.
	// Keep only button edges for this local occupant until its first valid send.
	internal struct SeatInput
	{
		Guid local;
		uint lastSent, released;
		int pressed;
		uint neutralSession;
		double nextNeutral;
		bool neutral;

		// Only silence a repeated, completely idle sample. Held controls
		// keep their original cadence and the first release always travels.
		internal bool ShouldSend( uint session, PilotInput input, float dx, float dy, int edges, double now )
		{
			if ( input.Keys != 0 || input.X != 0 || input.Y != 0 || dx != 0 || dy != 0 || edges != 0 )
			{
				neutral = false;
				return true;
			}
			if ( neutral && session == neutralSession && now < nextNeutral && now >= nextNeutral - .1 ) return false;
			neutral = true;
			neutralSession = session;
			nextNeutral = now + .1; // host watchdog is .3 s
			return true;
		}

		internal void Release()
		{
			local = Guid.Empty;
			released = lastSent;
			neutral = false;
			pressed = 0;
		}

		internal bool Ready( Guid player, Guid confirmed, uint session, ref int edges )
		{
			if ( player != local )
			{
				Release();
				local = player;
			}
			pressed |= edges;
			if ( player != confirmed || session == released ) return false;
			lastSent = session;
			edges = pressed;
			pressed = 0;
			return true;
		}
	}
	SeatInput pilotInput, gunnerInput;

	void SetCrew()
	{
		var p = Cockpit.GetOccupant();
		if ( p.IsValid() && Mission.IsValid() && !Mission.IsAssigned( this, p ) ) p = null;
		var g = Gunner.GetOccupant();
		if ( p != driver )
		{
			PilotId = p.IsValid() ? p.Id : Guid.Empty;
			PilotSession++;
		}
		if ( g != operatorSeat )
		{
			GunnerId = g.IsValid() ? g.Id : Guid.Empty;
			GunnerSession++;
		}
		if ( p != driver )
		{
			driver = p;
			yawRate = pitchRate = rollRate = 0;
			controls = default;
			forwardMissile = false;
			look = new SpeederView { Yaw = yaw, GoalYaw = yaw, Pitch = pitch, GoalPitch = pitch };
			if ( !p.IsValid() )
			{
				if ( !Mission.IsValid() && !Landed && !Landing && (lifting || Speed > 0) )
					AbandonFlight();
				else if ( !Landing ) Speed = 0;
				lifting = false;
				StopMotor();
			}
			if ( !g.IsValid() ) ResetTurret();
			if ( Chase && p.IsValid() ) Turret = true;
		}
		if ( g != operatorSeat || Turret && g.IsValid() )
		{
			operatorSeat = g;
			ResetTurret();
		}
	}

	void ResetTurret()
	{
		Turret = turretMissile = false;
		aim = default;
		Aim = default;
		sight = default;
		clock.ClearMouse();
		haveAim = false;
	}

	[Rpc.Host]
	static void Submit( Guid shipId, uint session, bool second, int keys, float x, float y, float dx, float dy, int edges, uint cockpitSession )
	{
		// An instance RPC can fail during engine dispatch after a ship is removed.
		if ( Game.ActiveScene?.Directory.FindComponentByGuid( shipId ) is not Outrider ship ||
			!ship.IsValid() || !ship.Active ) return;
		ship.Receive( Rpc.Caller, session, second, keys, x, y, dx, dy, edges, cockpitSession );
	}

	void Receive( Connection caller, uint session, bool second, int keys, float x, float y, float dx, float dy, int edges, uint cockpitSession )
	{
		if ( Health <= 0 || !Cockpit.IsValid() || !Gunner.IsValid() ) return;
		var owner = (second ? Gunner : Cockpit).GetOccupant();
		if ( !owner.IsValid() || caller == null || owner.Network.Owner != caller ) return;
		if ( !float.IsFinite( x ) || !float.IsFinite( y ) || !float.IsFinite( dx ) || !float.IsFinite( dy ) ) return;
		SetCrew();
		if ( session != (second ? GunnerSession : PilotSession) ) return;
		if ( second && cockpitSession != PilotSession ) edges &= ~1;
		Command( second, new PilotInput( (PilotKey)keys & (PilotKey.Z | PilotKey.A | PilotKey.Left |
			PilotKey.Right | PilotKey.Up | PilotKey.Down | PilotKey.X | PilotKey.Q),
			Math.Clamp( x,-16,16 ),Math.Clamp( y,-16,16 ),false ),Math.Clamp(dx,-180,180),Math.Clamp(dy,-180,180),edges );
	}

	void Capture( bool second )
	{
		var pc = (second ? Gunner : Cockpit).GetOccupant();
		ref var pending = ref (second ? ref gunnerInput : ref pilotInput);
		if ( !pc.IsValid() || pc.IsProxy )
		{
			pending.Release();
			return;
		}
		var frame = PilotFrame.Capture();
		var input = frame.Map( second || Turret ? PilotMode.Turret : PilotMode.Flight, true );
		var delta = Input.AnalogLook;
		int edges = (Input.Pressed("Reload") ? 1 : 0) | (Input.Pressed("attack2") ? 2 : 0)
			| (Input.Pressed("Duck") ? 4 : 0) | (Input.Pressed("Forward") ? 8 : 0);
		if ( Networking.IsHost ) Command( second,input,delta.yaw,delta.pitch,edges );
		else
		{
			uint session = second ? GunnerSession : PilotSession;
			if ( pending.Ready( pc.Id, second ? GunnerId : PilotId, session, ref edges ) &&
				pending.ShouldSend( session, input, delta.yaw, delta.pitch, edges, Time.NowDouble ) )
				Submit( Id,session,second,(int)input.Keys,input.X,input.Y,delta.yaw,delta.pitch,edges,PilotSession );
		}
	}

	internal void Command( bool second, PilotInput input, float dx, float dy, int edges )
	{
		if ( second && !operatorSeat.IsValid() || !second && !driver.IsValid() ) return;
		if ( second && (edges&1)!=0 && !driver.IsValid() && !Mission.IsValid() && TakeControls() ) return;
		if ( !second )
		{
			sincePilot = 0;
			if ( !Chase && (edges&1)!=0 && !operatorSeat.IsValid() && !Landed && !lifting && !Landing )
			{
				if ( Turret ) ResetTurret();
				else Turret = true;
				yawRate = pitchRate = rollRate = 0;
				controls = default;
				look = new SpeederView { Yaw=yaw, GoalYaw=yaw, Pitch=pitch, GoalPitch=pitch };
			}
			if ( !Mission.IsValid() && (edges&4)!=0 && !Landed )
			{
				if ( Turret ) ResetTurret();
				Landing = true;
				lifting = false;
			}
			else if ( (edges&8)!=0 && !Turret && (Landed || Landing) )
			{
				lifting = Landed;
				Landed = Landing = false;
				lift = WorldPosition.z + 25*S;
			}
		}
		if ( second || Turret )
		{
			sinceGun = 0;
			// PilotFrame already maps upward mouse movement to positive elevation.
			sight = input with { X = sight.X+input.X, Y = sight.Y+input.Y };
			turretMissile |= (edges&2)!=0;
		}
		else
		{
			controls = input;
			look.Look( dx,dy );
			forwardMissile |= (edges&2)!=0;
		}
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( assets == null || assets.Hull == null )
		{
			StopMotor();
			ClearShots();
			if ( !Bind() ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		}
		// Seat references can arrive after the guest hull. Keep effects and
		// destruction alive even when a seat is gone during teardown.
		if ( Health > 0 && Cockpit.IsValid() && Gunner.IsValid() )
		{
			if ( Networking.IsHost ) SetCrew();
			else Cockpit.Enabled = !Abandoned;
			Capture( false );
			Capture( true );
			if ( Networking.IsHost ) Step( Time.Delta );
			var gunner = Gunner.GetOccupant();
			bool localGun = gunner.IsValid() && !gunner.IsProxy;
			cameraMode.Update( localGun ? gunner : Cockpit.GetOccupant(), !localGun && !Turret, Input.Pressed( "View" ) );
		}
		else cameraMode.Release();
		if ( Health > 0 && Time.Delta > 0 ) engineScale = GlowStrength( Speed, ref glowSeed );
		AdvanceFx();
		UpdateMotor();
	}

	// Reload changes stations. Only the seated gunner can recover the
	// abandoned cockpit. Keep the wreck moving until the chair accepts them.
	bool TakeControls()
	{
		var next = operatorSeat;
		if ( Health <= 0 || Cockpit.IsOccupied || Gunner.GetOccupant() != next ) return false;
		Gunner.Eject( next );
		if ( Gunner.IsOccupied ) return false;
		Cockpit.Enabled = true;
		Cockpit.Sit( next );
		if ( Cockpit.GetOccupant() != next )
		{
			Cockpit.Enabled = !Abandoned;
			Gunner.Sit( next );
			return false;
		}
		if ( Abandoned )
		{
			var angles = WorldRotation.Angles();
			yaw = angles.yaw;
			pitch = -angles.pitch;
			bank = angles.roll;
			bailout = default;
			Abandoned = false;
			View = new Angles( -pitch, yaw, 0 );
		}
		cameraReady = false;
		SetCrew();
		return true;
	}

	void AbandonFlight()
	{
		var departure = lifting ? Vector3.Up * (100*S) : WorldRotation.Forward * (Speed*S);
		bailout.Begin( departure, Cockpit, WorldRotation.Angles().roll );
		Abandoned = true;
	}

	// Steering is advanced at render cadence. PC shot and turret clocks remain fixed.
	float yawRate, pitchRate, rollRate;
	void Step( float dt )
	{
		if ( Health <= 0 ) return;
		if ( dt<=0 ) return;
		int count = Math.Max( 1, (int)MathF.Ceiling(dt*60) );
		var input = sight with { X=sight.X/count, Y=sight.Y/count };
		sight = sight with { X=0, Y=0 };
		for ( int i=0; i<count && Health>0; i++ ) Advance( dt/count, input );
	}

	void Advance( float dt, PilotInput sample )
	{
		if ( (sincePilot += dt) > .3f ) controls = default;
		if ( (sinceGun += dt) > .3f ) { sample = sight = default; clock.ClearMouse(); }
		if ( driver.IsValid() )
		{
			if ( !Turret ) look.Advance( controls,dt );
			View = new Angles( -look.Pitch,look.Yaw,0 );
			if ( lifting || Landing ) ApproachGround(dt);
			else if ( !Landed && !Chase ) Fly(dt);
			if ( Mission.IsValid() && Health > 0 ) Mission.Advance( this, dt );
		}
		else if ( Abandoned )
		{
			if ( bailout.Advance( hull, dt, true ) ) Damage( Health );
		}
		else if ( Landing && !Mission.IsValid() ) ApproachGround( dt );
		if ( Health <= 0 ) return;
		double ticks = dt*60.0;
		while ( clock.Next( ref ticks, ref sample, out var command ) )
		{
			if ( Turret || operatorSeat.IsValid() )
			{
				priorAim = Aim;
				haveAim = true;
				aim.Step( command,Tick,true,true );
				Aim = new Angles( -aim.Pitch,aim.Yaw,0 );
			}
			Weapons();
		}
	}

	static float Short( float angle ) => angle - 360*MathF.Floor((angle+180)/360);

	// Critically damped response with a bounded rate for large mouse turns.
	static float Follow( float current, float goal, ref float rate, float limit, float response, float dt )
	{
		float delta = Short(current-goal);
		float spring = rate + response*delta;
		float decay = MathF.Exp(-response*dt);
		float change = (delta+spring*dt)*decay-delta;
		rate = Math.Clamp((rate-response*spring*dt)*decay,-limit,limit);
		return Short(current+Math.Clamp(change,-limit*dt,limit*dt));
	}

	void Fly( float dt )
	{
		float last = Speed;
		if ( !Turret )
		{
			// Flatgrass override. S can slow the ship below DATA30's 350 minimum.
			bool brake = controls.Held(PilotKey.A);
			float target = brake ? 30 : controls.Held(PilotKey.Z) ? 500 : 425;
			if ( Mission.IsValid() )
			{
				bool accelerate = controls.Held( PilotKey.Z );
				float goal = brake == accelerate ? 425 : brake ? 350 : 500;
				Speed = Math.Clamp( Speed + (goal - Speed) * .2f, 350, 500 );
			}
			else
			{
				Speed += (target-Speed)*(1-MathF.Exp(-(brake?3.5f:2.5f)*dt));
				if ( Math.Abs(target-Speed)<.05f ) Speed=target;
			}
			yaw = Follow(yaw,look.Yaw,ref yawRate,80,9,dt);
			pitch = Follow(pitch,look.Pitch,ref pitchRate,100,10,dt);
			if ( controls.Held(PilotKey.Q) )
			{
				rollRate += (-yawRate*1.5f-rollRate)*(1-MathF.Exp(-8*dt));
				bank = Short(bank+rollRate*dt);
			}
			else bank = Follow(bank,-yawRate*.4f,ref rollRate,120,8,dt);
		}
		var rot = Rotation.From( new Angles(-pitch,yaw,bank) );
		Sweep( WorldPosition + rot.Forward*((last+Speed)*.5f*S*dt),rot );
	}

	void ApproachGround( float dt )
	{
		yawRate=0;
		pitch = Follow(pitch,0,ref pitchRate,100,12,dt);
		bank = Follow(bank,0,ref rollRate,120,12,dt);
		if ( Math.Abs(pitch)<.1f ) pitch=pitchRate=0;
		if ( Math.Abs(bank)<.1f ) bank=rollRate=0;
		var rot = Rotation.From( new Angles(-pitch,yaw,bank) );
		Speed = Math.Max( 0,Speed-750*dt );
		Vector3 pos = WorldPosition;
		if ( lifting )
		{
			pos.z = Math.Min( lift,pos.z+100*S*dt );
			Gain = Math.Clamp(1-(lift-pos.z)/(25*S),0,1);
			if ( Sweep( pos,rot ) && pos.z >= lift ) lifting = false;
			return;
		}
		if ( pitch!=0 || bank!=0 )
		{
			Sweep(pos,rot);
			return;
		}
		var center = rot*hull.Center;
		var ground = Scene.Trace.Box( hull.Scale,pos+center,pos+center+Vector3.Down*120000 )
			.Rotated(rot).IgnoreGameObjectHierarchy(GameObject).Run();
		if ( !ground.Hit || ground.StartedSolid || ground.Normal.z < .95f )
		{
			Landing=false;
			return;
		}
		float height = ground.EndPosition.z-center.z+Pad;
		pos.z = Math.Max( height,pos.z-90*S*dt );
		Gain = Math.Clamp((pos.z-height)/(25*S),0,1);
		if ( Sweep( pos,rot ) && pos.z <= height+.01f && Speed == 0 )
		{
			Landed = true;
			Landing = false;
			SoundAt( off,pos );
		}
	}

	bool Sweep( Vector3 end, Rotation rot )
	{
		var center = rot*hull.Center;
		var tr = Scene.Trace.Box( hull.Scale,WorldPosition+center,end+center )
			.Rotated(rot).IgnoreGameObjectHierarchy(GameObject).Run();
		if ( !tr.Hit && !tr.StartedSolid )
		{
			WorldRotation = rot;
			WorldPosition = end;
			return true;
		}
		Contacts++;
		if ( !tr.StartedSolid ) WorldPosition = tr.EndPosition-center+tr.Normal*Pad;
		if ( !Landing && !lifting && Speed > 0 && VehicleWall.Bounce( tr, rot.Forward * Speed,
			500, MaxHealth, out var reflected, out float damage ) )
		{
			Damage( damage );
			SoundAt( hit,WorldPosition );
			if ( Health <= 0 ) return false;
			var angles = reflected.EulerAngles;
			yaw = angles.yaw;
			pitch = -angles.pitch;
			yawRate = pitchRate = 0;
			look = new SpeederView { Yaw = yaw, GoalYaw = yaw, Pitch = pitch, GoalPitch = pitch };
			View = new Angles( -pitch,yaw,0 );
			var turn = Rotation.From( new Angles( -pitch,yaw,bank ) );
			WorldPosition = VehicleWall.Separate( tr, hull, rot, turn, Pad );
			WorldRotation = turn;
			return false;
		}
		// Sandbox scenery impact. One damage event per approach.
		if ( Speed > 0 && !Landing && !tr.StartedSolid )
		{
			float severity = Math.Abs( tr.Normal.Dot(rot.Forward) )*Speed/500;
			Damage( MaxHealth*severity*severity );
			SoundAt( hit,WorldPosition );
		}
		Speed = 0;
		if ( Health > 0 && !Mission.IsValid() ) { Landing = true; lifting = false; }
		return false;
	}

	void StopMotor() { motor?.Stop(); motor=null; }
	void UpdateMotor()
	{
		if ( Landed || Health <= 0 || !Cockpit.IsValid() || !Cockpit.IsOccupied ) { StopMotor(); return; }
		if ( motor == null && engine != null ) motor = Sound.Play( engine,WorldPosition );
		if ( motor == null ) return;
		motor.Position = WorldPosition;
		motor.Pitch = .25f;
		motor.Volume = Landing || lifting ? Gain : 1;
	}
	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( NpcFx.VehicleDamage( this, Health, info ) ) Damage( info.Damage );
	}
	void Damage( float value )
	{
		if ( Health <= 0 || !float.IsFinite(value) || value<=0 ) return;
		Health = Math.Max( 0,Health-value );
		if ( Health > 0 ) return;
		foreach ( var seat in new[]{Cockpit,Gunner} )
		{
			if ( !seat.IsValid() ) continue;
			if ( seat.GetOccupant() is {} p && p.IsValid() ) seat.Eject( p );
			seat.Enabled=false;
		}
		if ( hull.IsValid() ) hull.Enabled=false;
		StopMotor();
		ClearShots();
		Detonate( WorldPosition,18 );
	}

	Rotation lastCamera;
	bool cameraReady;
	int glowSeed;
	float engineScale = 1;

	// 41AC7F..41ACDF stores thousandths in Stft +C8. Keep visual RNG
	// independent of weapons, other ships and the gameplay simulation.
	internal static float GlowStrength( float speed, ref int seed )
	{
		seed = unchecked( seed * 0x41c64e6d + 12345 );
		int sample = seed < 0 ? unchecked( -seed ) : seed;
		float gain = Math.Clamp( (float)(speed * .00448), 1, 2 );
		return (int)((gain + sample * (1.0 / 2147483648) * .15) * 1000) * .001f;
	}

	// 41B94F..41B9ED, 42A420. PC Y becomes local forward. The hidden
	// matrix contracts into the hull rather than moving the engine pivot.
	internal static Vector3 GlowScale( float strength, float alignment )
	{
		bool edge = alignment < .6f;
		float dot = edge ? .01f : alignment;
		float radius = dot * dot * strength;
		return new Vector3( edge ? .01f : 1.05f, radius, radius );
	}

	void ShowGlow( Rotation view )
	{
		glow.LocalScale = GlowScale( engineScale, WorldRotation.Forward.Dot( view.Forward ) );
	}

	protected override void OnPreRender()
	{
		gunnerBody.Update( Gunner );
		pilotBody.Update( Cockpit );
		if ( !body.IsValid() ) return;
		bool first = !Turret && cameraMode.FirstPerson && Cockpit.IsValid() &&
			Cockpit.GetOccupant() is {} local && local.IsValid() && !local.IsProxy;
		glow.Enabled = Health > 0 && !first && Scene.Camera.IsValid();
		body.Enabled = top.Enabled = bottom.Enabled = Health > 0 && !first;
		var turn = Aim.ToRotation();
		if ( Networking.IsHost && haveAim )
			turn = Rotation.Slerp( priorAim.ToRotation(), turn, clock.Fraction );
		top.LocalRotation = turn;
		bottom.LocalRotation = turn*Rotation.FromRoll(180);
		RenderFx();
		if ( Health <= 0 || !Scene.Camera.IsValid() || !Cockpit.IsValid() || !Gunner.IsValid() ) return;
		var p = Cockpit.GetOccupant();
		var g = Gunner.GetOccupant();
		bool gunner = g.IsValid() && !g.IsProxy;
		if ( !gunner && (!p.IsValid() || p.IsProxy) ) { cameraReady=false; ShowGlow( Scene.Camera.WorldRotation ); return; }
		if ( first )
		{
			cameraReady = false;
			VehicleView.PilotCamera( Scene.Camera, WorldTransform, true );
			VehicleHud.Draw( this, Health/MaxHealth, pilot:true );
			return;
		}
		bool station = Turret || gunner;
		var view = station ? WorldRotation*turn : View.ToRotation();
		if ( !station && cameraReady )
			view = Rotation.Slerp( lastCamera,view,1-MathF.Exp(-17*Time.Delta) );
		lastCamera = view;
		cameraReady = !station;
		// Keep the chase boom independent of hull roll.
		var focus = WorldPosition+(station?WorldRotation.Up:Vector3.Up)*100;
		var cam = focus-view.Forward*690+view.Up*140;
		if ( station ) cam=focus+view.Forward*16;
		var tr = Scene.Trace.Sphere( 6,focus,cam ).IgnoreGameObjectHierarchy(GameObject).Run();
		Scene.Camera.WorldPosition = tr.EndPosition;
		Scene.Camera.WorldRotation = view;
		ShowGlow( view );
		VehicleHud.Draw( this, Health/MaxHealth, station );
	}
	protected override void OnDisabled()
	{
		pilotBody.Release();
		gunnerBody.Release();
		cameraMode.Release();
		// Do not reactivate child renderers during hierarchy teardown.
		// OnPreRender owns visibility when the craft resumes.
		if ( body.IsValid() ) body.Enabled = false;
		if ( top.IsValid() ) top.Enabled = false;
		if ( bottom.IsValid() ) bottom.Enabled = false;
		if ( glow.IsValid() ) glow.Enabled = false;
	}
	protected override void OnDestroy()
	{
		cameraMode.Release();
		StopMotor();
		ClearShots();
		if ( Networking.IsHost )
		{
			if ( Cockpit.IsValid() && Cockpit.GetOccupant() is {} p && p.IsValid() ) Cockpit.Eject(p);
			if ( Gunner.IsValid() && Gunner.GetOccupant() is {} g && g.IsValid() ) Gunner.Eject(g);
		}
		driver = operatorSeat = null;
		assets=null;
	}
}
