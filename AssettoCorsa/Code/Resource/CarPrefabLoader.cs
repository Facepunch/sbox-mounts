using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace AssettoCorsa;

/// <summary>
/// A drivable car prefab built the way the Facepunch buggy is: one dynamic
/// <see cref="Rigidbody"/> with a rigged <see cref="SkinnedModelRenderer"/> body
/// model (wheel meshes skinned to <c>wheel_*_spin</c> bones), a <see cref="ModelCollider"/>,
/// a <see cref="BaseChair"/> for entering/driving, and a serialized
/// <c>FourWheelVehicle</c> component (sandbox game code cannot be referenced from
/// mount code, so it is injected into the prefab JSON). AC data from `data.acd`
/// (or loose `data/`) tunes engine/gearbox/steering/axles.
/// </summary>
public sealed class CarPrefabLoader( string carDirRel, string mainKn5Rel ) : ResourceLoader<GameMount>, ITitleProvider, IThumbnailProvider
{
	const float Meter = 39.37f;

	static Vector3 ToSandboxPosition( float[] v ) => new Vector3( -v[2], -v[0], v[1] ) * Meter;
	static Vector3 ToSandboxPosition( Vector3 v ) => new Vector3( -v.z, -v.x, v.y ) * Meter;

	// Car bodies face +X (Source forward) with +Y left. The raw -> sandbox mapping
	// above is a 180 degree yaw off that convention, so vehicle models/prefabs use
	// the forward-facing mapping from the AC coordinates directly.
	static Vector3 ToCarPosition( float[] v ) => new Vector3( v[2], v[0], v[1] ) * Meter;
	static Vector3 ToCarPosition( Vector3 v ) => new Vector3( v.z, v.x, v.y ) * Meter;

	// Title is provided by the loader directly (builder metadata alone is not
	// consulted for registration-time listing).
	public string Title => carDirRel[(carDirRel.LastIndexOf( '/' ) + 1)..].Replace( '_', ' ' );

	// Menu icons come from the AC promo image directly. Without this provider the
	// engine renders every PreviewModel (full body model + all materials/textures)
	// at game start to generate icons — minutes of HDD loading. Decode is guarded
	// (progressive/malformed JPEGs are rejected before Skia, see TextureDecode).
	Texture thumbnail;
	bool thumbnailTried;
	readonly object thumbnailLock = new();

	public Texture Thumbnail
	{
		get
		{
			lock ( thumbnailLock )
			{
				if ( thumbnailTried ) return thumbnail;
				thumbnailTried = true;
				try
				{
					foreach ( var name in new[] { "ui/preview.jpg", "ui/preview.png" } )
					{
						var rel = $"{carDirRel}/{name}";
						if ( !Host.FileSystem.FileExists( rel ) ) continue;
						var data = Host.FileSystem.ReadAllBytes( rel ).ToArray();
						thumbnail = TextureDecode.FromImageBytes( data, rel );
						if ( thumbnail is not null ) break;
					}
				}
				catch { thumbnail = null; }
				return thumbnail;
			}
		}
	}


	CarData LoadCarData()
	{
		var files = new Dictionary<string, byte[]>( StringComparer.OrdinalIgnoreCase );
		var acdRel = $"{carDirRel}/data.acd";
		if ( Host.FileSystem.FileExists( acdRel ) )
		{
			var carName = carDirRel[(carDirRel.LastIndexOf( '/' ) + 1)..];
			var key = Acd.KeyFromString( carName );
			if ( key is null ) return null;
			var acd = Acd.Decrypt( Host.FileSystem.ReadAllBytes( acdRel ).ToArray(), key );
			foreach ( var kv in acd.Files ) files[kv.Key] = kv.Value;
		}
		else
		{
			var dataDir = $"{carDirRel}/data";
			foreach ( var rel in Host.FileSystem.FindFile( dataDir, "*.*", false ) )
			{
				var name = System.IO.Path.GetFileName( rel.Replace( '\\', '/' ) );
				files[name] = Host.FileSystem.ReadAllBytes( $"{dataDir}/{rel.Replace( '\\', '/' )}" ).ToArray();
			}
		}
		return CarDataParser.Parse( files );
	}

	protected override object Load()
	{
		var data = LoadCarData();
		if ( data is null ) return null;

		var kn5 = GameMount.OpenKn5( Host.FileSystem, mainKn5Rel );

		// Wheel corners present + hub positions (AC space), from node names.
		var corners = new Dictionary<string, Vector3>();
		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			if ( kn5.Nodes[i].Mesh is null ) continue;
			var corner = ModelLoader.WheelCornerOf( kn5, i, out var hub );
			if ( corner is not null && !corners.ContainsKey( corner ) )
				corners[corner] = hub;
		}
		// The native rig needs all four wheel hardpoints baked into the model.
		if ( corners.Count < 4 || !( corners.ContainsKey( "LF" ) && corners.ContainsKey( "RF" ) && corners.ContainsKey( "LR" ) && corners.ContainsKey( "RR" ) ) )
			return null;

		var steeringAxis = ComputeSteeringAxis( kn5, data );
		var centerOfMass = ComputeCenterOfMass( data, corners );

		var carName = carDirRel[(carDirRel.LastIndexOf( '/' ) + 1)..];
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", carName )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", $"mount://{Host.Ident}/{GameMount.BodyModelPath( mainKn5Rel )}" );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, carName ) { NetworkMode = NetworkMode.Object };

			var bodyModel = Model.Load( $"mount://{Host.Ident}/{GameMount.BodyModelPath( mainKn5Rel )}" );

			// Same component layout as the Facepunch buggy: rigged body renderer,
			// dynamic rigidbody with convex hull collider, and a BaseChair seat.
			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = bodyModel;
			renderer.CreateBoneObjects = true;

			var bodyPhysics = root.AddComponent<Rigidbody>();
			bodyPhysics.MotionEnabled = true;
			bodyPhysics.MassOverride = data.Mass;
			bodyPhysics.StartAsleep = false;
			bodyPhysics.EnhancedCcd = true;

			var bodyCollider = root.AddComponent<ModelCollider>();
			bodyCollider.Model = bodyModel;
			bodyCollider.Static = false;

			var seatLocal = data.DriverEyes is not null
				? ToCarPosition( data.DriverEyes ) + new Vector3( -4f, 0f, -22f )
				: new Vector3( 0f, 0f, 14f );
			var eyeLocal = seatLocal + new Vector3( 0f, 0f, 22f );

			var seatGo = new GameObject( true, "sit" ) { Parent = root, WorldPosition = seatLocal };
			var eyeGo = new GameObject( true, "eye" ) { Parent = root, WorldPosition = eyeLocal };

			float maxHubY = corners.Values.Max( h => ToCarPosition( h ).y );
			float minHubY = corners.Values.Min( h => ToCarPosition( h ).y );
			var leftExit = new GameObject( true, "exit_left" ) { Parent = root, WorldPosition = new Vector3( seatLocal.x, maxHubY + 55f, seatLocal.z - 6f ) };
			var rightExit = new GameObject( true, "exit_right" ) { Parent = root, WorldPosition = new Vector3( seatLocal.x, minHubY - 55f, seatLocal.z - 6f ) };
			var backExit = new GameObject( true, "exit_back" ) { Parent = root, WorldPosition = new Vector3( seatLocal.x - 110f, seatLocal.y, seatLocal.z - 6f ) };

			var chair = root.AddComponent<BaseChair>();
			chair.SeatPosition = seatGo;
			chair.EyePosition = eyeGo;
			chair.ExitPoints = new[] { leftExit, rightExit, backExit };
			chair.TooltipTitle = "Drive";
			chair.TooltipIcon = "directions_car";
			chair.SitPose = BaseChair.AnimatorSitPose.Chair;
		}

		var prefab = builder.Create();
		if ( prefab is not null )
			InjectFourWheelVehicle( prefab, data, steeringAxis, centerOfMass );
		return prefab;
	}

	static string Vec3Text( Vector3 v ) => FormattableString.Invariant( $"{v.x:G9},{v.y:G9},{v.z:G9}" );

	/// <summary>
	/// AC body-space center of mass in sandbox car space (inches): longitudinal
	/// position from suspensions.ini CG_LOCATION (front weight fraction) along the
	/// actual kn5 wheelbase, height from tyres.ini radius minus BASEY per axle.
	/// </summary>
	static Vector3 ComputeCenterOfMass( CarData data, Dictionary<string, Vector3> cornersAc )
	{
		float frontX = 0.5f * ( ToCarPosition( cornersAc["LF"] ).x + ToCarPosition( cornersAc["RF"] ).x );
		float rearX = 0.5f * ( ToCarPosition( cornersAc["LR"] ).x + ToCarPosition( cornersAc["RR"] ).x );
		float wheelbase = frontX - rearX;
		float cgLocation = Math.Clamp( data.CgLocation, 0.05f, 0.95f );
		// CG_LOCATION is the fraction of weight on the front axle, so the CG sits
		// (1 - frontFraction) of the wheelbase behind the front axle.
		float x = frontX - ( 1f - cgLocation ) * wheelbase;

		// BASEY is the wheel centre's Y relative to the CG (negative = below CG).
		float frontHeight = ( MathF.Max( data.TyreRadiusFront, 0.05f ) - data.BaseYFront ) * Meter;
		float rearHeight = ( MathF.Max( data.TyreRadiusRear, 0.05f ) - data.BaseYRear ) * Meter;
		float z = Math.Clamp( 0.5f * ( frontHeight + rearHeight ), 2f, 36f );

		return new Vector3( x, 0f, z );
	}

	static Vector3 ToCarDirection( Vector3 v ) => new Vector3( v.z, v.x, v.y );

	static float ComputeTopSpeedMph( CarData data )
	{
		float axleRatio = MathF.Max( 0.5f, MathF.Abs( data.FinalRatio ) );
		float topGear = data.GearRatios.Length > 0 ? MathF.Max( 0.2f, MathF.Abs( data.GearRatios[^1] ) ) : 1f;
		float radiusM = MathF.Max( data.TyreRadiusRear, data.TyreRadiusFront );
		float rpm = data.LimiterRpm > 0f ? data.LimiterRpm : 6000f;
		float mph = ( rpm / ( topGear * axleRatio ) ) * MathF.Tau / 60f * radiusM * 2.23694f;
		return Math.Clamp( mph, 5f, 150f );
	}

	/// <summary>
	/// Speed (as a fraction of FWV's MaxSpeed) where the automatic gearbox upshifts out
	/// of gear <paramref name="gearIndex"/> (0-based). Matches UpdateGearbox's wheel-rpm
	/// formula using the harmonic mean of the two axle radii and ShiftUpRpm.
	/// </summary>
	static float ComputeUpshiftFraction( CarData data, int gearIndex, float topSpeedMph )
	{
		if ( gearIndex < 0 || gearIndex >= data.GearRatios.Length - 1 ) return 1f;
		float ratio = data.GearRatios[gearIndex];
		if ( ratio <= 0.01f ) return 1f;

		float axleRatio = MathF.Max( 0.5f, MathF.Abs( data.FinalRatio ) );
		float rf = MathF.Max( data.TyreRadiusFront, 0.05f );
		float rr = MathF.Max( data.TyreRadiusRear, 0.05f );
		float radiusM = 2f / ( 1f / rf + 1f / rr );
		float shiftUpRpm = MathF.Max( data.LimiterRpm, 1000f ) * 0.95f;
		float wheelRadPerSec = shiftUpRpm * MathF.Tau / 60f / ( axleRatio * ratio );
		float shiftMph = wheelRadPerSec * radiusM * 2.23694f;
		return shiftMph / MathF.Max( topSpeedMph, 1f );
	}

	/// <summary>
	/// Local steering column axis pointing at the driver, taken from the STEER_HR/STEER_LR
	/// node's world basis (AC rotates the wheel about its local Z, as rustyAC does),
	/// converted to car space. Falls back to the buggy's axis when the car has no node.
	/// </summary>
	static Vector3 ComputeSteeringAxis( Kn5 kn5, CarData data )
	{
		var fallback = new Vector3( -0.93999f, 0f, 0.342f );
		var steerNode = ModelLoader.FindSteeringWheelNode( kn5, out _ );
		if ( steerNode < 0 ) return fallback;

		var m = Kn5IO.WorldMatrix( kn5, steerNode );
		var axisAc = new Vector3( m[2][0], m[2][1], m[2][2] );
		if ( axisAc.LengthSquared < 1e-8f ) return fallback;
		axisAc = axisAc.Normal;

		var posAc = new Vector3( m[3][0], m[3][1], m[3][2] );
		if ( data.DriverEyes is { Length: 3 } eyes )
		{
			var toDriver = new Vector3( eyes[0], eyes[1], eyes[2] ) - posAc;
			if ( axisAc.Dot( toDriver ) < 0f ) axisAc = -axisAc;
		}
		else if ( axisAc.z > 0f )
		{
			// AC's car forward is +Z, so the column points rearward toward the driver.
			axisAc = -axisAc;
		}

		var axis = ToCarDirection( axisAc );
		return axis.LengthSquared > 1e-8f ? axis.Normal : fallback;
	}

	/// <summary>
	/// Adds the sandbox <c>FourWheelVehicle</c> component to the serialized prefab and
	/// points its <c>Seat</c> at the BaseChair. Mount code only references engine
	/// assemblies, so the game-side component is injected the same way buggy.prefab
	/// stores it. The prefab scene is built lazily from <see cref="PrefabFile.RootObject"/>,
	/// so mutating the JSON before first spawn is picked up.
	/// </summary>
	static void InjectFourWheelVehicle( PrefabFile prefab, CarData data, Vector3 steeringAxis, Vector3 centerOfMass )
	{
		if ( prefab?.RootObject is not JsonObject rootJson ) return;
		if ( rootJson["Components"] is not JsonArray components ) return;

		var rootGuid = GuidText( rootJson["__guid"] );
		string chairGuid = null;
		foreach ( var node in components )
		{
			if ( node is not JsonObject component ) continue;
			var type = component["__type"]?.ToString();
			if ( type == "Sandbox.BaseChair" || type == "BaseChair" )
				chairGuid = GuidText( component["__guid"] );
		}
		if ( string.IsNullOrEmpty( rootGuid ) || string.IsNullOrEmpty( chairGuid ) )
		{
			Log.Warning( $"CarPrefabLoader: BaseChair/root guid not found in prefab '{prefab.ResourcePath}', FourWheelVehicle not injected" );
			return;
		}

		var vehicleGuid = Guid.NewGuid();
		components.Add( BuildFourWheelVehicleJson( data, rootGuid, chairGuid, vehicleGuid, steeringAxis, centerOfMass ) );
		components.Add( BuildVehicleSoundsJson( rootGuid, vehicleGuid, data ) );
	}

	/// <summary>Prefab JSON stores guids as Guid nodes (or strings); return the bare id.</summary>
	static string GuidText( JsonNode node )
	{
		if ( node is null ) return null;
		try { return node.GetValue<Guid>().ToString(); }
		catch { }
		try { return node.GetValue<string>().Trim( '"' ); }
		catch { }
		return node.ToString().Trim( '"' );
	}

	static JsonObject BuildFourWheelVehicleJson( CarData data, string rootGuid, string chairGuid, Guid vehicleGuid, Vector3 steeringAxis, Vector3 centerOfMass )
	{
		const float Gravity = 600f;

		float wheelMassFront = MathF.Max( data.HubMassFront, 5f );
		float wheelMassRear = MathF.Max( data.HubMassRear, 5f );
		float axleRatio = MathF.Max( 0.5f, MathF.Abs( data.FinalRatio ) );
		float radiusM = MathF.Max( data.TyreRadiusRear, data.TyreRadiusFront );

		// Peak crank horsepower from the AC torque curve (Nm * rpm * 2pi / 60 / 745.7).
		float horsepower = 0f;
		foreach ( var p in data.PowerCurve )
			horsepower = MathF.Max( horsepower, p.TorqueNm * p.Rpm * MathF.Tau / 60f / 745.7f );
		if ( horsepower <= 0f ) horsepower = 300f;

		float wheelRpmAtLimiter = data.LimiterRpm > 0f ? data.LimiterRpm : 6000f;
		float topSpeedMph = ComputeTopSpeedMph( data );
		float reverseRatio = MathF.Abs( data.ReverseRatio );
		float reverseMph = reverseRatio > 0.05f
			? Math.Clamp( ( wheelRpmAtLimiter * 0.5f / ( reverseRatio * axleRatio ) ) * MathF.Tau / 60f * radiusM * 2.23694f, 1f, 60f )
			: 20f;

		var traction = ( data.Traction ?? string.Empty ).ToUpperInvariant();
		float frontTorque, rearTorque;
		if ( traction.Contains( "AWD" ) || traction.Contains( "4WD" ) || traction.Contains( "ALL" ) )
		{
			frontTorque = 0.5f;
			rearTorque = 0.5f;
		}
		else if ( traction.Contains( "FWD" ) || traction.Contains( "FRONT" ) )
		{
			frontTorque = 1f;
			rearTorque = 0f;
		}
		else
		{
			frontTorque = 0f;
			rearTorque = 1f;
		}

		float brakeFront = Math.Clamp( data.BrakeFrontShare, 0.1f, 0.9f );
		float steerLock = data.SteerLockDeg > 0f ? data.SteerLockDeg : 25f;
		steerLock = Math.Clamp( steerLock, 8f, 45f );

		var gears = new JsonArray();
		foreach ( var gear in data.GearRatios )
			gears.Add( JsonValue.Create( MathF.Max( gear, 0.1f ) ) );

		var forward = new JsonObject { ["Action"] = "Forward" };
		var back = new JsonObject { ["Action"] = "Backward" };
		var left = new JsonObject { ["Action"] = "Left" };
		var right = new JsonObject { ["Action"] = "Right" };
		var boost = new JsonObject { ["Action"] = "Run" };
		var handbrake = new JsonObject { ["Action"] = "Jump" };

		return new JsonObject
		{
			["__type"] = "FourWheelVehicle",
			["__guid"] = JsonValue.Create( vehicleGuid ),
			["__enabled"] = true,
			["Flags"] = 0L,
			["Seat"] = new JsonObject
			{
				["_type"] = "component",
				["component_id"] = chairGuid,
				["go"] = rootGuid,
				["component_type"] = "BaseChair",
			},
			["Body"] = new JsonObject
			{
				["MassCenterOverride"] = Vec3Text( centerOfMass ),
				["MassOverride"] = MathF.Max( 100f, data.Mass - 2f * ( wheelMassFront + wheelMassRear ) ),
				["AddGravity"] = 0.5f,
				["MaxAngularVelocity"] = 720f,
			},
			["Engine"] = new JsonObject
			{
				["Horsepower"] = horsepower,
				["MaxRpm"] = MathF.Max( data.LimiterRpm, 1000f ),
				["MaxSpeed"] = topSpeedMph,
				["MaxReverseSpeed"] = reverseMph,
				["AutobrakeSpeedGain"] = 1.1f,
				["AutobrakeSpeedFactor"] = 3f,
				["AxleRatio"] = axleRatio,
				["GearRatios"] = gears,
				["ShiftUpRpm"] = MathF.Max( data.LimiterRpm, 1000f ) * 0.95f,
				["ShiftDownRpm"] = MathF.Max( data.LimiterRpm, 1000f ) * 0.4f,
				["BoostForce"] = 1.5f,
				["BoostDuration"] = 3f,
				["BoostDelay"] = 3f,
				["BoostMaxSpeed"] = MathF.Min( 150f, topSpeedMph * 1.1f ),
				["BoostLowSpeedFactor"] = 1f,
			},
			["Steering"] = new JsonObject
			{
				["DegreesSlow"] = steerLock,
				["DegreesFast"] = steerLock * 0.7f,
				["DegreesBoost"] = steerLock * 0.5f,
				["SteeringExponent"] = 1.4f,
				["SpeedSlow"] = 14f,
				["SpeedFast"] = 20f,
				["SteeringRateSlow"] = 4f,
				["SteeringRateFast"] = 2f,
				["SteeringRestRateSlow"] = 4f,
				["SteeringRestRateFast"] = 2f,
				["TurnThrottleReduceSlow"] = 0.01f,
				["TurnThrottleReduceFast"] = 2f,
				["BrakeSteeringRateFactor"] = 6f,
				["ThrottleSteeringRestRateFactor"] = 2f,
				["BoostSteeringRestRateFactor"] = 1.7f,
				["BoostSteeringRateFactor"] = 1.7f,
				["PowerSlideAccel"] = 125f,
				["BurnoutSpinAccel"] = 300f,
				["BurnoutSpinRate"] = 90f,
			},
			["FrontAxle"] = BuildAxleJson( data, true, frontTorque, brakeFront ),
			["RearAxle"] = BuildAxleJson( data, false, rearTorque, 1f - brakeFront ),
			["Forward"] = forward,
			["Back"] = back,
			["Left"] = left,
			["Right"] = right,
			["Boost"] = boost,
			["Handbrake"] = handbrake,
			["Gravity"] = Gravity,
			["SteeringWheelAngle"] = 90f,
			["SteeringWheelAxis"] = Vec3Text( steeringAxis ),
		};
	}

	static JsonObject BuildAxleJson( CarData data, bool front, float torqueFactor, float brakeFactor )
	{
		float radius = ( front ? data.TyreRadiusFront : data.TyreRadiusRear ) * Meter;
		float width = ( front ? data.TyreWidthFront : data.TyreWidthRear ) * Meter;
		float mass = front ? data.HubMassFront : data.HubMassRear;
		float grip = front ? data.GripFront : data.GripRear;

		return new JsonObject
		{
			["WheelRadius"] = MathF.Max( radius, 4f ),
			["TyreWidth"] = MathF.Max( width, 3f ),
			["WheelMass"] = MathF.Max( mass, 5f ),
			["Friction"] = MathF.Max( grip, 0.3f ),
			["BrakeFriction"] = 0.6f,
			["SkidFriction"] = 0.2f,
			["RollingResistance"] = 0.02f,
			["SpringAdditionalLength"] = 6f,
			["MaximumCompression"] = 13f,
			["SpringConstant"] = 40f,
			["SpringDamping"] = 0.5f,
			["StabilizerConstant"] = 8f,
			["SpringDampingCompression"] = 1.5f,
			["TorqueFactor"] = torqueFactor,
			["BrakeFactor"] = brakeFactor,
		};
	}

	/// <summary>
	/// Native VehicleSounds component wired to the FourWheelVehicle. Uses the base game's
	/// vehicle sound events (AC's own engine audio lives in FMOD banks that s&amp;box cannot
	/// play directly).
	/// </summary>
	static JsonObject BuildVehicleSoundsJson( string rootGuid, Guid vehicleGuid, CarData data )
	{
		static JsonObject SoundRef( string id, string path ) => new()
		{
			["Id"] = id,
			["Path"] = path,
		};

		JsonObject State( string state, string id, string path, float minTime ) => new()
		{
			["State"] = state,
			["Sound"] = SoundRef( id, path ),
			["MinTime"] = minTime,
		};

		const string FirstGearId = "8ef29b78-d983-42bf-9063-648672af44e9";
		const string SecondGearId = "bb6ed7c6-a484-4264-b10e-42f414f57c48";
		const string ThirdGearId = "6a293297-e32b-4803-a709-80d0ece3bd69";
		const string FourthGearId = "97cfb859-bfa0-4c31-9b05-e0950a7f8736";

		// Each sound state is a fixed engine loop. Play the looping gear recordings
		// (never the short rev blip), with Resume states matching their gear so lifting
		// and reapplying throttle doesn't jump to another pitch.
		var states = new JsonArray
		{
			State( "StartIdle", "d9340982-a610-42ae-bce5-1076a85ac699", "sounds/vehicles/buggy/engine_start.sound", 4f ),
			State( "Idle", "09346dc3-6760-4cfb-a53f-f2b4968debeb", "sounds/vehicles/buggy/engine_idle.sound", 0f ),
			State( "Reverse", "ff7dbb58-f0d8-4f3e-98da-cf6bf3116015", "sounds/vehicles/buggy/reverse.sound", 0.5f ),
			State( "Gear0", FirstGearId, "sounds/vehicles/buggy/firstgear.sound", 0.5f ),
			State( "Gear0Resume", FirstGearId, "sounds/vehicles/buggy/firstgear.sound", 0.75f ),
			State( "Gear1", SecondGearId, "sounds/vehicles/buggy/secondgear.sound", 0.5f ),
			State( "Gear1Resume", SecondGearId, "sounds/vehicles/buggy/secondgear.sound", 0.5f ),
			State( "Gear2", ThirdGearId, "sounds/vehicles/buggy/thirdgear.sound", 0.5f ),
			State( "Gear2Resume", ThirdGearId, "sounds/vehicles/buggy/thirdgear.sound", 0.5f ),
			State( "Gear3", FourthGearId, "sounds/vehicles/buggy/fourthgear.sound", 0.5f ),
			State( "Gear3Resume", FourthGearId, "sounds/vehicles/buggy/fourthgear.sound", 0.5f ),
			State( "Gear4", FourthGearId, "sounds/vehicles/buggy/fourthgear.sound", 0.5f ),
			State( "Gear4Resume", FourthGearId, "sounds/vehicles/buggy/fourthgear.sound", 0.5f ),
			State( "SlowdownHighSpeed", "eec3741a-9c86-4431-918a-ae66b66c693f", "sounds/vehicles/buggy/throttleoff_fastspeed.sound", 2f ),
			State( "Slowdown", "10affe72-51db-416f-9c68-4abf8fb7cfed", "sounds/vehicles/buggy/throttleoff_slowspeed.sound", 2f ),
			State( "Turbo", "2cc6212c-6623-45d8-8e3a-e85b02d2a954", "sounds/vehicles/buggy/turbo_on.sound", 2.5f ),
			State( "Shutdown", "fd9b8462-8400-46c6-9a67-781d29795da5", "sounds/vehicles/buggy/engine_stop.sound", 0f ),
		};

		// Sound gear thresholds follow where this car's actual gearbox upshifts, and
		// SpeedApproachFactor is fast so sound states track speed instead of lagging
		// behind the (much faster than buggy) car.
		float maxSpeed = ComputeTopSpeedMph( data );
		float b0 = Math.Clamp( ComputeUpshiftFraction( data, 0, maxSpeed ), 0.05f, 0.98f );
		float b1 = Math.Clamp( ComputeUpshiftFraction( data, 1, maxSpeed ), b0 + 0.02f, 0.985f );
		float b2 = Math.Clamp( ComputeUpshiftFraction( data, 2, maxSpeed ), b1 + 0.02f, 0.99f );
		float b3 = Math.Clamp( ComputeUpshiftFraction( data, 3, maxSpeed ), b2 + 0.02f, 0.995f );

		var gears = new JsonArray
		{
			new JsonObject { ["MaxSpeed"] = b0, ["SpeedApproachFactor"] = 4f },
			new JsonObject { ["MaxSpeed"] = b1, ["SpeedApproachFactor"] = 4f },
			new JsonObject { ["MaxSpeed"] = b2, ["SpeedApproachFactor"] = 4f },
			new JsonObject { ["MaxSpeed"] = b3, ["SpeedApproachFactor"] = 4f },
			new JsonObject { ["MaxSpeed"] = 1.5f, ["SpeedApproachFactor"] = 4f },
			new JsonObject { ["MaxSpeed"] = 2.0f, ["SpeedApproachFactor"] = 4f },
		};

		JsonObject Crash( float minSpeed, string id, string path, bool dropsToIdle ) => new()
		{
			["MinSpeed"] = minSpeed,
			["Sound"] = SoundRef( id, path ),
			["DropsToIdle"] = dropsToIdle,
		};

		var crashes = new JsonArray
		{
			Crash( 80f, "62a83d83-29c5-47dc-b216-a1379125990f", "sounds/vehicles/buggy/impact_small.sound", false ),
			Crash( 250f, "430e7fde-1262-4d49-aec6-af3fd9400a0d", "sounds/vehicles/buggy/impact_medium.sound", true ),
			Crash( 500f, "df4d6854-2205-485e-967e-cd0d9c830ee5", "sounds/vehicles/buggy/impact_heavy.sound", true ),
		};

		return new JsonObject
		{
			["__type"] = "VehicleSounds",
			["__guid"] = JsonValue.Create( Guid.NewGuid() ),
			["__enabled"] = true,
			["Flags"] = 0L,
			["Vehicle"] = new JsonObject
			{
				["_type"] = "component",
				["component_id"] = vehicleGuid.ToString(),
				["go"] = rootGuid,
				["component_type"] = "FourWheelVehicle",
			},
			["States"] = states,
			["Gears"] = gears,
			["CrashSounds"] = crashes,
			["BackfireSound"] = SoundRef( "fde16a87-ec9b-4d9c-80a1-af55db1d818f", "sounds/vehicles/buggy/backfire.sound" ),
			["CrackleRate"] = 6f,
			["CrackleRevs"] = 0.55f,
			["LimiterRate"] = 3f,
			["ShiftPops"] = true,
			["SkidSound"] = SoundRef( "d03c333e-eb04-470c-b0ee-487775e63855", "sounds/vehicles/buggy/skid_normalfriction.sound" ),
			["SuspensionSound"] = SoundRef( "a893935a-3e7e-40f7-beeb-97d41c671d4c", "sounds/vehicles/buggy/suspension.sound" ),
			["SuspensionMinSpeed"] = 50f,
			["SuspensionMaxSpeed"] = 200f,
			["SuspensionCooldown"] = 0.3f,
			["Horn"] = new JsonObject { ["Action"] = "Attack1" },
			["HornSound"] = SoundRef( "39fb423f-8c33-4338-ab73-fe1475c025b6", "sounds/vehicles/buggy/horn.sound" ),
			["HornFadeTime"] = 0.1f,
			["ImpactCooldown"] = 0.15f,
		};
	}
}
