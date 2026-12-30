using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

// Keep normal voluntary bailouts until a lethal strike. Forced ejection on
// impact, disconnect or mission cleanup still uses BaseChair.Eject.
public sealed class SpeederChair : BaseChair
{
	public override bool CanLeave( PlayerController player ) =>
		GetComponent<Snowspeeder>() is not { Crashing: true } && base.CanLeave( player );
}

// The chair owns entry, exit and normal player control.
public sealed class Snowspeeder : Component, Component.IDamageable
{
	GameObject hullVisual;
	[Sync( SyncFlags.FromHost )] Vector3 FlashPosition { get; set; }
	[Sync( SyncFlags.FromHost )] float FlashStarted { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Exploding { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Crashing { get; private set; }
	[Sync( SyncFlags.FromHost )] internal int PanelPose { get; private set; }
	readonly ModelRenderer[] panels = new ModelRenderer[4];
	[Sync( SyncFlags.FromHost )] float CrashStarted { get; set; }
	float crashTime;
	Guid radarId;
	float radarUntil;
	ModelRenderer flash;
	SpeederAssets assets;
	// At most nine PC anchors. Clients draw the same curve without acquiring
	// a walker, consuming ammunition or applying Trip a second time.
	[Sync( SyncFlags.FromHost )] NetList<Vector3> Knots { get; set; } = new();
	[Sync( SyncFlags.FromHost )] Vector3 CableOrigin { get; set; }
	[Sync( SyncFlags.FromHost )] Rotation CableBasis { get; set; } = Rotation.Identity;
	[Sync( SyncFlags.FromHost )] Vector3 CableTail { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 CableControl { get; set; }
	[Sync( SyncFlags.FromHost )] float CableFraction { get; set; }
	[Sync( SyncFlags.FromHost )] float CableNotice { get; set; }
	[Sync( SyncFlags.FromHost )] int CableAmmo { get; set; } = 3;
	[Sync( SyncFlags.FromHost )] WalkerTowTarget CableTarget { get; set; }
	[Sync( SyncFlags.FromHost )] int CableDirection { get; set; }
	[Sync( SyncFlags.FromHost )] bool CableAttached { get; set; }
	public int Harpoons => Networking.IsHost ? tow?.Ammo ?? 0 : CableAmmo;
	public int Anchors => tow?.Count ?? 0;
	public bool Towing => Networking.IsHost ? tow?.Attached == true : CableAttached;
	TowCable tow;
	internal float TowMessageLeft => (Networking.IsHost ? tow?.MessageUntil ?? 0 : Math.Abs(CableNotice)) - Time.Now;
	internal bool TowLost => Networking.IsHost ? tow?.Lost == true : CableNotice < 0;
	SoundEvent[] cues;
	public HothBlasters Blasters { get; private set; }
	public float MaxHealth => VehicleCombat.SpeederHealth;
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = VehicleCombat.SpeederHealth;
	[Sync( SyncFlags.FromHost )] public float Speed { get; private set; }
	public int Pairs { get; private set; }
	public int Contacts { get; private set; }
	public int Hits { get; private set; }
	[Property] public float MouseSensitivity { get; set; } = 1;
	SpeederView steering;
	public float AimYaw => steering.Yaw;
	public float AimPitch => steering.Pitch;
	public bool Flying => pilot.IsValid() && !Landed;
	[Sync( SyncFlags.FromHost )] public bool Landing { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Landed { get; private set; } = true;
	[Sync( SyncFlags.FromHost )] Guid PilotId { get; set; }
	[Sync( SyncFlags.FromHost )] uint PilotSession { get; set; }
	[Sync( SyncFlags.FromHost )] Angles RemoteView { get; set; }
	Outrider.SeatInput pending;
	PilotInput remote;
	TimeSince sinceInput;
	bool lifting;
	[Sync( SyncFlags.FromHost )] float engineGain { get; set; }
	public bool EnginePlaying => motor?.IsPlaying == true;
	public float Clearance { get; private set; }
	internal SpeederAttitude Attitude;
	const float Scale = PcMeshes.Scale;
	VehicleView cameraMode;
	VehicleBailout bailout;
	[Sync( SyncFlags.FromHost )] bool Abandoned { get; set; }
	CabinOccupant pilotBody;
	ModelRenderer exterior;
	BaseChair seat;
	internal BaseChair Cockpit => seat;
	internal HothMission Mission;
	[Sync( SyncFlags.FromHost )] internal HothGenerator Director { get; set; }
	[Sync( SyncFlags.FromHost )] internal PlayerController Assigned { get; set; }
	[Sync( SyncFlags.FromHost )] internal int Wave { get; private set; }
	int returnTurn;

	internal void BeginWave( Transform pose, int index )
	{
		WorldTransform = pose;
		Wave = index;
		PanelPose = 0;
		radarId = default;
		returnTurn = 0;
		Landed = false;
		Speed = 0;
		engineGain = 1;
		tow?.Clear();
		Attitude = new SpeederAttitude { Heading = pose.Rotation.Yaw(), Pitch = -pose.Rotation.Angles().pitch };
		steering = new SpeederView { Yaw = Attitude.Heading, GoalYaw = Attitude.Heading,
			Pitch = Attitude.Pitch, GoalPitch = Attitude.Pitch };
		RemoteView = pose.Rotation.Angles();
		remote = default;
		PilotSession++;
	}
	bool Authorized( PlayerController player ) => Mission is null ||
		(Mission.IsValid() && Mission.Active && Assigned == player && SewerScripts.Living( player ));
	PlayerController pilot;
	BoxCollider hull;
	bool hostInitialized;
	SoundHandle motor;
	SoundEvent engine;
	float cooldown;
	internal static SoundEvent SoundFor( string file )
	{
		var sound = SoundFile.Load( $"mount://sote/sounds/{file}.vsnd" );
		return sound?.IsValid == true ? new SoundEvent { Sounds = [sound], DistanceAttenuation = true,
			Distance = 1000 * Scale, MinDistance = 10 * Scale } : null;
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		var asset = SpeederAssets.Current();
		if ( asset == null )
		{
			Log.Warning( "Snowspeeder requires mounted SOTE DATA03" );
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		assets = asset;
		BindVisual( asset );
		if ( !Networking.IsHost ) return;
		PrepareSeat( asset );
		BindWeapons( asset );
		Attitude.Heading = WorldRotation.Yaw();
		hostInitialized = true;
	}

	internal void Resume( HothMission owner )
	{
		Mission = owner;
		PrepareSeat( assets );
		BindWeapons( assets );
		var angles = WorldRotation.Angles();
		Attitude = new SpeederAttitude { Heading = angles.yaw, Pitch = -angles.pitch, Bank = angles.roll };
		steering = new SpeederView { Yaw = RemoteView.yaw, GoalYaw = RemoteView.yaw,
			Pitch = -RemoteView.pitch, GoalPitch = -RemoteView.pitch };
		tow.Mirror( Knots, CableOrigin, CableBasis, CableTail, CableControl, CableFraction );
		tow.Resume( CableAmmo, CableAttached, CableTarget, CableDirection );
		hostInitialized = true;
	}

	internal void PrepareSeat( SpeederAssets asset )
	{
		hull = GetComponent<BoxCollider>();
		if ( !hull.IsValid() )
		{
			// Both spawn paths place the model bottom on the surface.
			hull = GameObject.AddComponent<BoxCollider>();
			if ( Mission is null ) WorldPosition += Vector3.Up * LandingPad;
		}
		hull.Scale = asset.Hull.Bounds.Size;
		hull.Center = asset.Hull.Bounds.Center;
		seat = GetComponent<BaseChair>() ?? GameObject.AddComponent<SpeederChair>();
		seat.AllowWeapons = false;
		seat.TooltipTitle = "Pilot snowspeeder";
		GameObject Point( string name, Vector3 position )
		{
			var point = new GameObject( true, name ) { Parent = GameObject };
			point.LocalPosition = position;
			point.LocalRotation = Rotation.Identity;
			return point;
		}
		if ( !seat.SeatPosition.IsValid() ) seat.SeatPosition = Point( "Pilot position", Vector3.Zero );
		if ( seat.ExitPoints == null || !seat.ExitPoints.Any() )
			seat.ExitPoints = [Point( "Port exit", new Vector3( 0, 130, 0 ) )];
	}

	void BindVisual( SpeederAssets asset )
	{
		// Dynamic mesh names cannot be resolved as compiled files by a guest.
		// Only the chair and collider belong to the network hierarchy.
		if ( !hullVisual.IsValid() )
		{
			hullVisual = GameObject.Children.FirstOrDefault( child => child.Name == "Spdr" )
				?? new GameObject( GameObject, true, "Spdr" );
			hullVisual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			hullVisual.LocalTransform = new( Vector3.Zero, Rotation.Identity );
			exterior = hullVisual.GetComponent<ModelRenderer>( true ) ?? hullVisual.AddComponent<ModelRenderer>();
		}
		exterior.Model = asset.Body;
		SpeederPanels.Bind( hullVisual, asset, panels );
	}

	// 475FD7–476062. Only the local pilot's radar can produce this cue.
	internal void RadarContact( Component contact, bool cockpit )
	{
		if ( Time.Now > radarUntil ) radarId = default;
		if ( !contact.IsValid() || Crashing || Health <= 0 ) return;
		radarUntil = Time.Now + 1;
		if ( radarId == contact.Id ) return;
		radarId = contact.Id;
		// 474A06 chooses the cockpit overlay for a zero second argument.
		// 476020 uses the same argument to mute the external view.
		if ( !cockpit ) return;
		if ( NpcFx.Sample( 67 ) is not {} sound ) return;
		var handle = Sound.Play( sound );
		handle.ListenLocal = true;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = false;
		handle.Pitch = .25f;
		handle.Volume = NpcFx.Gain( 32000 );
	}

	void BindWeapons( SpeederAssets asset )
	{
		if ( Blasters.IsValid() ) Blasters.Release();
		Blasters = asset.BlastersFor( Scene );
		if ( tow == null ) tow = new TowCable( asset.Cable );
		else tow.Rebind( asset.Cable );
		cues = [SoundFor( "lever1" ), SoundFor( "proton1" ), SoundFor( "crunch2" ),
			SoundFor( "beeps" ), SoundFor( "bikehit2" )];
	}

	internal void Cue( int index )
	{
		if ( index == 5 )
		{
			NpcFx.SoundAt( this, 29, WorldPosition, Game.Random.Float( .0625f, .1875f ), 32000 );
			return;
		}
		if ( cues?[index] is not {} sound ) return;
		Sound.Play( sound, WorldPosition ).Pitch = index switch { 0 or 2 => 0.125f, 4 => (0.5f + Game.Random.Float()) * 0.125f, _ => 0.25f };
	}

	void BeginCrash()
	{
		if ( Exploding || Crashing ) return;
		if ( Landed || Abandoned || !seat.IsOccupied ) { Explode(); return; }
		Crashing = true;
		CrashStarted = Time.Now;
		crashTime = 0;
		Landing = lifting = false;
		engineGain = 1;
		tow?.Clear();
		pilot = seat.GetOccupant();
		StartMotor();
	}

	// Player state 5 (4715F4, 477374, 47753D, 477814, 472CD3).
	// Unlike route-controlled wingmen the pilot still has throttle and yaw.
	void Crash( PilotInput input, float dt )
	{
		if ( !pilot.IsValid() || seat.GetOccupant() != pilot || !Authorized( pilot ) )
		{
			Explode();
			return;
		}
		crashTime += dt;
		if ( Game.Random.Float() < .5f )
			NpcFx.Emit( this, WorldPosition, Game.Random.Float( 2.5f, 3.5f ), .5f, 1, true, NpcFx.Gray( 10, 150 ) );
		if ( Game.Random.Float() < .5f )
			NpcFx.Emit( this, WorldPosition, Game.Random.Float( 2.5f, 3.5f ), 0, 1, true );
		if ( crashTime > 5 ) { Explode(); return; }
		bool blocked = Mission.IsValid() && Mission.Battle.InOutro;
		Speed = PilotMotion.SpeederSpeed( input, 5, blocked, false, false );
		var start = WorldPosition;
		var end = start + WorldRotation.Forward * (Speed * Scale * dt);
		Clearance = FlightClearance( start, end, out bool floor );
		Attitude.Bank += 10;
		if ( Attitude.Bank >= 180 ) Attitude.Bank -= 360;
		if ( input.Held( PilotKey.Right ) || input.X > .2f ) Attitude.Heading += 4;
		if ( input.Held( PilotKey.Left ) || input.X < -.2f ) Attitude.Heading -= 4;
		Attitude.Pitch += (-2 - (Math.Abs( Attitude.Pitch ) > 10 ? Attitude.Pitch : 0)) * .2f;
		var rotation = Rotation.From( new Angles( -Attitude.Pitch, Attitude.Heading, Attitude.Bank ) );
		var center = rotation * hull.Center;
		var hit = Scene.Trace.Box( hull.Scale, start + center, end + center ).Rotated( rotation )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		WorldPosition = hit.StartedSolid ? start : hit.Hit ? hit.EndPosition - center : end;
		WorldRotation = rotation;
		if ( hit.StartedSolid || hit.Hit || (floor && Clearance < 5) ) { Explode(); return; }
		PanelPose = SpeederPanels.Advance( PanelPose, Attitude.Bank, input, blocked );
		UpdateMotor();
	}

	void Explode()
	{
		if ( Exploding ) return;
		if ( Mission.IsValid() ) Mission.Battle?.LostPilot();
		Exploding = true;
		Crashing = false;
		Stop();
		if ( seat.GetOccupant() is {} occupant && occupant.IsValid() ) seat.Eject( occupant );
		seat.Enabled = false;
		hull.Enabled = false;
		Cue( 5 );
		FlashPosition = WorldPosition + NpcFx.Scatter( 2.5f, 2.5f );
		FlashStarted = Time.Now;
		ShowExplosion();
	}

	void ShowExplosion()
	{
		hullVisual.Enabled = false;
		var frames = assets.Explosion;
		int index = frames.Length - 1 - (int)(Math.Max( 0, Time.Now - FlashStarted ) / .05f);
		if ( index < 0 )
		{
			if ( flash.IsValid() ) flash.Enabled = false;
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		if ( !flash.IsValid() )
		{
			var obj = new GameObject( GameObject, true, "Spdr explosion" );
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			flash = obj.AddComponent<ModelRenderer>();
		}
		flash.WorldPosition = FlashPosition;
		flash.Model = frames[index];
	}

	void ReleasePilot()
	{
		if ( Networking.IsHost && PilotId != Guid.Empty )
		{
			PilotId = Guid.Empty;
			PilotSession++;
		}
		pending.Release();
		radarId = default;
		remote = default;
		cameraMode.Release();
		tow?.Clear();
		motor?.Stop();
		motor = null;
		pilot = null;
		cooldown = 0;
	}

	void Stop()
	{
		ReleasePilot();
		bailout = default;
		if ( Networking.IsHost && Abandoned ) Abandoned = false;
		Landing = lifting = false;
		engineGain = Landed ? 0 : 1;
		Speed = 0;
	}

	protected override void OnUpdate()
	{
		// During disconnect IsHost can flip before the old guest scene retires.
		// A received seat and visual cable do not own a flight simulation.
		if ( Networking.IsHost && (!hostInitialized || !hull.IsValid()) ) return;
		UpdateCraft();
		if ( !Networking.IsActive || !this.IsValid() || assets?.Cable == null ) return;
		if ( !Networking.IsHost )
		{
			if ( tow == null && Knots.Count > 0 ) tow = new TowCable( assets.Cable );
			tow?.Mirror( Knots, CableOrigin, CableBasis, CableTail, CableControl, CableFraction );
			return;
		}
		if ( tow == null ) return;
		float notice = tow.Lost ? -tow.MessageUntil : tow.MessageUntil;
		if ( CableNotice != notice ) CableNotice = notice;
		if ( CableAmmo != tow.Ammo ) CableAmmo = tow.Ammo;
		if ( CableTarget != tow.Anchor ) CableTarget = tow.Anchor;
		if ( CableDirection != tow.Direction ) CableDirection = tow.Direction;
		if ( CableAttached != tow.Attached ) CableAttached = tow.Attached;
		if ( tow.Count == 0 && Knots.Count == 0 ) return;
		tow.Publish( Knots, out var start, out var rotation, out var end, out var control, out var progress );
		if ( tow.Count == 0 ) return;
		if ( CableOrigin != start ) CableOrigin = start;
		if ( CableBasis != rotation ) CableBasis = rotation;
		if ( CableTail != end ) CableTail = end;
		if ( CableControl != control ) CableControl = control;
		if ( CableFraction != progress ) CableFraction = progress;
	}

	void UpdateCraft()
	{
		if ( assets == null ) return;
		if ( assets.Hull == null )
		{
			var next = SpeederAssets.Current();
			motor?.Stop();
			motor = null;
			engine = null;
			if ( next == null ) return;
			assets = next;
			if ( exterior.IsValid() ) BindVisual( assets );
			if ( !Networking.IsHost ) { tow?.Rebind( assets.Cable ); return; }
			hull.Scale = assets.Hull.Bounds.Size;
			hull.Center = assets.Hull.Bounds.Center;
			BindWeapons( assets );
			if ( pilot.IsValid() && !Exploding ) StartMotor();
		}
		if ( !seat.IsValid() ) seat = GetComponent<BaseChair>( true );
		if ( !seat.IsValid() ) { cameraMode.Release(); return; }
		if ( !Networking.IsHost )
		{
			if ( Exploding ) ShowExplosion();
			seat.Enabled = !Abandoned && (Health > 0 || Crashing);
			crashTime = Crashing ? Math.Clamp( Time.Now - CrashStarted, 0, 5 ) : 0;
			if ( !Landed && !Abandoned && (Health > 0 || Crashing) && (PilotId != Guid.Empty || Landing) )
			{
				StartMotor();
				UpdateMotor();
			}
			else { motor?.Stop(); motor = null; }
			if ( pilot != seat.GetOccupant() ) radarId = default;
			pilot = seat.GetOccupant();
			cameraMode.Update( pilot, true, Input.Pressed( "View" ) );
			if ( pilot.IsValid() && !pilot.IsProxy && (Health > 0 || Crashing) ) SendInput();
			else pending.Release();
			return;
		}
		if ( Health <= 0 )
		{
			if ( !Exploding )
			{
				if ( !Crashing ) BeginCrash();
				if ( Crashing )
				{
					var inputFrame = !pilot.IsValid() ? default : pilot.IsProxy ?
						(sinceInput > .3f ? default : remote) : PilotFrame.Capture().Map( PilotMode.Snowspeeder );
					Crash( inputFrame, Time.Delta );
					remote = remote with { X = 0, Y = 0 };
				}
			}
			else ShowExplosion();
			return;
		}
		var driver = seat.GetOccupant();
		if ( driver.IsValid() && !Authorized( driver ) )
		{
			seat.Eject( driver );
			ReleasePilot();
			return;
		}
		if ( !driver.IsValid() )
		{
			if ( pilot != null || motor != null )
			{
				if ( Mission is null && !Landed && !Landing && (lifting || Speed > 0) )
				{
					var departure = lifting ? Vector3.Up * (30*Scale) : WorldRotation.Forward * (Speed*Scale);
					bailout.Begin( departure, seat, WorldRotation.Angles().roll );
					Abandoned = true;
					lifting = false;
				}
				ReleasePilot();
			}
			if ( Abandoned || Landing )
			{
				int steps = Math.Max( 1, (int)MathF.Ceiling( Time.Delta * 60 ) );
				for ( int i=0; i<steps && Health>0; i++ )
				{
					if ( Abandoned )
					{
						if ( bailout.Advance( hull, Time.Delta/steps, true ) ) TakeHit( Health );
					}
					else if ( Landing ) Approach( Time.Delta/steps );
				}
			}
			return;
		}
		if ( driver != pilot )
		{
			ReleasePilot();
			pilot = driver;
			PilotId = driver.Id;
			PilotSession++;
			steering = default;
			steering.Yaw = steering.GoalYaw = Attitude.Heading;
			steering.Pitch = steering.GoalPitch = Attitude.Pitch;
			StartMotor();
		}
		if ( driver.IsProxy )
		{
			if ( sinceInput > .3f ) remote = default;
			Simulate( remote, Time.Delta );
			remote = remote with { X = 0, Y = 0 };
			RemoteView = new Angles( -AimPitch, AimYaw, 0 );
			return;
		}
		var frame = PilotFrame.Capture();
		cameraMode.Update( pilot, true, frame.View );
		var input = frame.Map( PilotMode.Snowspeeder );
		LandingCommand( Input.Pressed( "Duck" ), Input.Pressed( "Forward" ) );
		var look = Input.AnalogLook;
		Look( look.yaw, look.pitch );
		Simulate( input, Time.Delta );
	}

	void SendInput()
	{
		var frame = PilotFrame.Capture();
		var input = frame.Map( PilotMode.Snowspeeder );
		var look = Input.AnalogLook;
		int edges = (Input.Pressed( "Duck" ) ? 1 : 0) | (Input.Pressed( "Forward" ) ? 2 : 0);
		if ( pending.Ready( pilot.Id, PilotId, PilotSession, ref edges ) &&
			pending.ShouldSend( PilotSession, input, look.yaw, look.pitch, edges, Time.NowDouble ) )
			Submit( Id, PilotSession, (int)input.Keys, input.X, input.Y, look.yaw, look.pitch, edges );
	}

	[Rpc.Host]
	static void Submit( Guid id, uint session, int keys, float x, float y, float yaw, float pitch, int edges )
	{
		if ( Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not Snowspeeder ship ||
			!ship.IsValid() || !ship.Active || (ship.Health <= 0 && !ship.Crashing) || !ship.seat.IsValid() ||
			ship.PilotSession != session || Rpc.Caller == null ||
			!float.IsFinite( x ) || !float.IsFinite( y ) || !float.IsFinite( yaw ) || !float.IsFinite( pitch ) ) return;
		var driver = ship.seat.GetOccupant();
		if ( !driver.IsValid() || !driver.IsProxy || driver != ship.pilot ||
			driver.Network.Owner != Rpc.Caller || driver.Id != ship.PilotId || !ship.Authorized( driver ) ) return;
		const PilotKey mask = PilotKey.Z | PilotKey.A | PilotKey.Left | PilotKey.Right | PilotKey.X | PilotKey.C;
		ship.remote = new( (PilotKey)keys & mask, Math.Clamp( ship.remote.X+x,-.87f,.87f ),
			Math.Clamp( ship.remote.Y+y,-.87f,.87f ), false );
		ship.sinceInput = 0;
		if ( ship.Crashing ) return;
		ship.LandingCommand( (edges&1)!=0, (edges&2)!=0 );
		ship.Look( Math.Clamp( yaw,-180,180 ), Math.Clamp( pitch,-180,180 ) );
	}

	internal void Look( float yaw, float pitch )
	{
		steering.Look( yaw * MouseSensitivity, pitch * MouseSensitivity );
	}

	// 477756 adjusts the proposed angles by five times the PC frame duration.
	static float Integrate( float from, float target, float dt )
	{
		float diff = target - from;
		if ( diff > 180 ) diff -= 360;
		if ( diff < -180 ) diff += 360;
		return from + diff * 5 * dt;
	}

	internal void Simulate( PilotInput input, float dt )
	{
		if ( dt <= 0 || Health <= 0 ) return;
		int steps = Math.Max( 1, (int)MathF.Ceiling( dt * 30 ) );
		for ( int i = 0; i < steps && Health > 0; ++i ) Step( input, dt / steps );
	}

	void Step( PilotInput input, float dt )
	{
		if ( Mission.IsValid() && (Mission.Briefing || Mission.Battle.Complete) ) return;
		steering.Advance( input, dt );
		if ( Landed ) return;
		if ( Landing || lifting )
		{
			PanelPose = SpeederPanels.Advance( PanelPose, Attitude.Bank, input, Landing );
			Approach( dt );
			return;
		}
		Speed = SpeederView.Throttle( Speed, input, dt );
		var start = WorldPosition;
		var end = start + WorldRotation.Forward * (Speed * Scale * dt);
		float? forcedTurn = null;
		Clearance = FlightClearance( start, end, out bool hasFloor );
		if ( Mission.IsValid() && Mission.Battle != null )
		{
			var frame = Mission.WorldTransform;
			var delta = Mission.Battle.Current.Center - frame.PointToLocal( start ) / Scale;
			forcedTurn = Boundary( ref returnTurn, delta, frame.Rotation.Inverse * WorldRotation.Forward, Attitude.Bank );
		}
		var before = Attitude;
		Attitude.Aim( input, AimYaw, AimPitch, forcedTurn );
		if ( hasFloor && Clearance < 25 )
		{
			if ( Clearance < 10 && Attitude.Pitch < -5 )
			{
				// 477612–477655 gates the subtraction, not the impact cue.
				if ( !Mission.IsValid() || !Mission.Battle.InOutro ) TakeHit( 15 * VehicleCombat.SpeederRatio );
				if ( Health <= 0 ) return;
				Cue( 4 );
			}
			float t = 1 - Clearance * 0.04f;
			Attitude.Pitch = Math.Max( Attitude.Pitch, Clearance < 10 ? 80 : t * t * 120 - 40 );
		}
		else if ( Clearance > 125 )
		{
			float t = (Clearance - 125) / 75;
			Attitude.Pitch = Math.Min( Attitude.Pitch, Clearance > 200 ? -80 : 40 - t * t * 120 );
		}
		Attitude.Heading = Integrate( before.Heading, Attitude.Heading, dt );
		Attitude.Pitch = Integrate( before.Pitch, Attitude.Pitch, dt );
		Attitude.Bank = Integrate( before.Bank, Attitude.Bank, dt );
		if ( forcedTurn.HasValue ) steering.Yaw = steering.GoalYaw = Attitude.Heading;
		var rotation = Rotation.From( new Angles( -Attitude.Pitch, Attitude.Heading, Attitude.Bank ) );
		var center = rotation * hull.Center;
		var contact = Scene.Trace.Box( hull.Scale, start + center, end + center ).Rotated( rotation )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( contact.Hit || contact.StartedSolid )
		{
			Contacts++;
			if ( contact.GameObject?.GetComponentInParent<WalkerTowTarget>().IsValid() == true && !contact.StartedSolid )
			{
				TakeHit( Math.Abs( rotation.Forward.Dot( contact.Normal ) ) * 300 * VehicleCombat.SpeederRatio, true );
				if ( Exploding ) return;
				Cue( 5 );
				float knock = Vector3.Cross( rotation.Forward, contact.Normal ).z * 45;
				Attitude.Heading += knock;
				Attitude.Bank += knock;
			}
			if ( VehicleWall.Bounce( contact, WorldRotation.Forward * Speed, 190, MaxHealth,
				out var reflected, out float damage ) )
			{
				WorldPosition = contact.EndPosition - center;
				TakeHit( damage, true );
				if ( Exploding ) return;
				Cue( 4 );
				var angles = reflected.EulerAngles;
				Attitude.Heading = angles.yaw;
				Attitude.Pitch = -angles.pitch;
				steering = new SpeederView { Yaw = angles.yaw, GoalYaw = angles.yaw,
					Pitch = Attitude.Pitch, GoalPitch = Attitude.Pitch };
				var turn = Rotation.From( new Angles( angles.pitch, angles.yaw, Attitude.Bank ) );
				WorldPosition = VehicleWall.Separate( contact, hull, rotation, turn, LandingPad );
				WorldRotation = turn;
			}
			else if ( !contact.StartedSolid )
			{
				WorldPosition = contact.EndPosition - center;
				WorldRotation = rotation;
			}
			// Allow the driver to turn out of an obstructed path.
			else
			{
				var escape = Scene.Trace.Box( hull.Scale, end + center, end + center ).Rotated( rotation )
					.IgnoreGameObjectHierarchy( GameObject ).Run();
				if ( !escape.StartedSolid && !escape.Hit )
				{
					WorldPosition = end;
					WorldRotation = rotation;
				}
			}
		}
		else
		{
			WorldPosition = end;
			WorldRotation = rotation;
		}
		if ( Health <= 0 ) return;
		tow.Update( this, input.Harpoon, dt );
		PanelPose = SpeederPanels.Advance( PanelPose, Attitude.Bank, input, Mission.IsValid() && Mission.Battle.InOutro );
		UpdateMotor();
		if ( !input.Held( PilotKey.X ) ) cooldown = Math.Min( cooldown, 0.1f );
		if ( cooldown > 0 ) cooldown -= dt;
		if ( input.Held( PilotKey.X ) && cooldown <= 0 && Health > 0 )
		{
			Fire( -1 );
			Fire( 1 );
			NpcFx.SoundAt( this, 61, WorldPosition, .25f, 20000 );
			cooldown = 0.3f;
			Pairs++;
		}
	}

	// 4727C2 enters state 2 only while flying outward. 47126B latches
	// the turn direction until 477279 releases it 150 units inside.
	internal static float? Boundary( ref int sign, Vector3 delta, Vector3 forward, float bank )
	{
		const float radius = LevelData.HothWave.Radius;
		float distance = delta.Length;
		float dot = delta.Normal.Dot( forward );
		if ( sign == 0 && distance > radius && dot < 0 )
			sign = bank < -30 ? -1 : bank > 30 || Vector3.Cross( delta, forward ).z >= 0 ? 1 : -1;
		if ( distance < radius - 150 ) sign = 0;
		if ( sign == 0 ) return null;
		return dot > .866f ? 0 : 70 * sign;
	}

	// Sandbox-only approach. Edges are consumed once per rendered input
	// frame, independently of the number of flight integration steps.
	internal void LandingCommand( bool land, bool launch )
	{
		if ( Mission != null ) return;
		if ( land && !Landed && !Landing )
		{
			Landing = true;
			lifting = false;
			tow.Clear();
		}
		else if ( launch && (Landing || Landed) )
		{
			Landing = Landed = false;
			lifting = true;
			StartMotor();
		}
	}

	float FlightClearance( Vector3 start, Vector3 end, out bool hasFloor )
	{
		if ( Mission.IsValid() && Mission.Battle != null )
		{
			var point = Mission.WorldTransform.PointToLocal( end ) / Scale;
			float height = Mission.Level.Ground.Height( point.x, point.y, out _, out _ );
			hasFloor = true;
			return point.z - (height == HothGround.Missing ? 0 : height);
		}
		// Cover descent without reaching above the flight path into a roof.
		var ground = Scene.Trace.Ray( end.WithZ( Math.Max( start.z, end.z ) ), end + Vector3.Down * 10000 * Scale )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		hasFloor = ground.Hit && !ground.StartedSolid && ground.Normal.z >= 0.5f;
		return (end.z - (hasFloor ? ground.EndPosition.z : 0)) / Scale;
	}

	void StartMotor()
	{
		engine ??= NpcFx.Sample( 62 );
		if ( engine == null || (motor != null && !motor.IsStopped) || Landed ) return;
		motor = Sound.Play( engine, WorldPosition );
		motor.Pitch = 0.25f;
		motor.Volume = engineGain * NpcFx.Gain( Crashing ? 32000 : 20000 );
	}

	void UpdateMotor()
	{
		if ( Networking.IsHost && pilot.IsValid() && (motor == null || motor.IsStopped) ) StartMotor();
		if ( motor == null ) return;
		motor.Position = WorldPosition;
		float pitch = Networking.IsHost ? Attitude.Pitch : -WorldRotation.Angles().pitch;
		motor.Pitch = SpeederPanels.MotorPitch( PanelPose, pitch, crashTime );
		motor.Volume = engineGain * NpcFx.Gain( Crashing ? 32000 : 20000 );
	}

	const float LandingPad = 0.1f;
	internal static float ParkHeight( BoxCollider box ) => box.Scale.z * 0.5f - box.Center.z + LandingPad;

	void Approach( float dt )
	{
		var start = WorldPosition;
		var yaw = Rotation.FromYaw( Attitude.Heading );
		const float fadeHeight = 20 * Scale;
		var center = yaw * hull.Center;
		var floor = Scene.Trace.Box( hull.Scale, start + center, start + center + Vector3.Down * (10000 * Scale) )
			.Rotated( yaw ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < 0.99f ||
			floor.GameObject?.GetComponentInParent<WalkerTowTarget>().IsValid() == true )
		{
			Landing = lifting = false;
			engineGain = 1;
			UpdateMotor();
			return;
		}

		float gap = Math.Max( 0, start.z + center.z - floor.EndPosition.z - LandingPad );
		var end = start;
		if ( lifting )
		{
			// Sweep contact positions can differ by a fraction of a unit.
			if ( gap >= fadeHeight - 0.01f )
			{
				lifting = false;
				engineGain = 1;
				UpdateMotor();
				return;
			}
			end.z += Math.Min( fadeHeight - gap, 30 * Scale * dt );
		}
		else
		{
			Speed *= MathF.Exp( -5 * dt );
			if ( Speed < 1 ) Speed = 0;
			end += yaw.Forward * (Speed * Scale * dt);
			if ( Speed == 0 && Attitude.Pitch == 0 && Attitude.Bank == 0 )
			{
				float rate = Math.Clamp( 3 * gap, 2 * Scale, 50 * Scale );
				end.z -= Math.Min( gap, rate * dt );
			}
		}

		float Level( float angle )
		{
			float value = angle * MathF.Exp( -8 * dt );
			return Math.Abs( value ) < 0.1f ? 0 : value;
		}
		float pitch = Level( Attitude.Pitch );
		float bank = Level( Attitude.Bank );
		var rotation = Rotation.From( new Angles( -pitch, Attitude.Heading, bank ) );
		var offset = rotation * hull.Center;
		var sweep = Scene.Trace.Box( hull.Scale, start + offset, end + offset )
			.Rotated( rotation ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( sweep.StartedSolid || sweep.Hit )
		{
			Speed = 0;
			if ( lifting || sweep.StartedSolid )
			{
				Landing = lifting = false;
				engineGain = 1;
			}
			UpdateMotor();
			return;
		}

		WorldRotation = rotation;
		WorldPosition = end;
		Attitude.Pitch = pitch;
		Attitude.Bank = bank;
		gap = Math.Max( 0, gap + (end.z - start.z) );
		Clearance = (gap + ParkHeight( hull )) / Scale;
		float gain = Math.Clamp( gap / fadeHeight, 0, 1 );
		engineGain = gain * gain * (3 - 2 * gain);
		UpdateMotor();
		if ( Landing && Speed == 0 && pitch == 0 && bank == 0 && gap <= 0.01f )
		{
			Landing = false;
			Landed = true;
			PanelPose = 0;
			engineGain = 0;
			motor?.Stop();
			motor = null;
		}
	}

	void Fire( int sign )
	{
		var start = WorldPosition + WorldRotation * new Vector3( 10, sign * 3.5f, 0 ) * Scale;
		Blasters.Fire( GameObject, start, WorldRotation, 1, VehicleCombat.SpeederBolt, 20 );
		NpcFx.Muzzle( this, start, .75f, .1f, true );
	}

	internal void RecordHit() => Hits++;

	void TakeHit( float damage, bool impact = false )
	{
		if ( Health <= 0 || damage <= 0 || !float.IsFinite( damage ) ) return;
		Health = Math.Max( 0, Health - damage );
		if ( Health <= 0 && seat.IsValid() )
		{
			if ( impact ) Explode();
			else BeginCrash();
		}
	}

	BlastCredit blast;
	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( hostInitialized && NpcFx.VehicleDamage( this, Health, info ) ) TakeHit( ArmorSource.SpeederLoss( info, hull, ref blast ) );
	}

	protected override void OnPreRender()
	{
		pilotBody.Update( seat );
		if ( Exploding && flash.IsValid() && Scene.Camera.IsValid() )
		{
			flash.WorldRotation = Rotation.LookAt( Scene.Camera.WorldPosition - flash.WorldPosition ) * Rotation.FromYaw( -90 );
			return;
		}
		bool cinematic = Director.IsValid() && Director.Cinematic;
		bool visible = (Health > 0 || Crashing) && (cinematic || !cameraMode.FirstPerson);
		if ( exterior.IsValid() ) exterior.Enabled = visible;
		SpeederPanels.Show( PanelPose, assets?.Panels, panels, visible );
		if ( cinematic || !pilot.IsValid() || pilot.IsProxy || !Scene.Camera.IsValid() ) return;
		if ( cameraMode.FirstPerson )
		{
			VehicleView.PilotCamera( Scene.Camera, WorldTransform, false );
			VehicleHud.Draw( this, Health/MaxHealth, pilot:true );
			return;
		}
		var view = Networking.IsHost ? Rotation.From( new Angles( -AimPitch, AimYaw, 0 ) ) : RemoteView.ToRotation();
		var look = view.Forward;
		var focus = WorldPosition + Vector3.Up * 48;
		var ray = Scene.Trace.Sphere( 8, focus, focus - look * 380 + view.Up * 90 )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		Scene.Camera.WorldPosition = ray.EndPosition;
		Scene.Camera.WorldRotation = view;
		VehicleHud.Draw( this, Health/MaxHealth );
	}

	protected override void OnDisabled()
	{
		pilotBody.Release();
		motor?.Stop();
		motor = null;
		radarId = default;
		SpeederPanels.Show( PanelPose, assets?.Panels, panels, false );
		cameraMode.Release();
		if ( exterior.IsValid() ) exterior.Enabled = false;
	}

	protected override void OnDestroy()
	{
		hostInitialized = false;
		Stop();
		tow?.Destroy();
		if ( Blasters.IsValid() ) Blasters.Release();
		Blasters = null;
		assets = null;
		if ( hullVisual.IsValid() ) hullVisual.Destroy();
		if ( flash.IsValid() ) flash.GameObject.Destroy();
		tow = null;
		cues = null;
		engine = null;
	}
}
