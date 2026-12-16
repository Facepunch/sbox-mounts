using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AssettoCorsa;

/// <summary>
/// A drivable car prefab: body (wheel meshes excluded) on a dynamic physics body,
/// four wheel assemblies (own models recentered at their hubs, dynamic bodies,
/// <see cref="WheelJoint"/> suspension/steering/drive), AC data from `data.acd`
/// (or loose `data/`) driving torque/gears/brakes via <see cref="AcCar"/>.
/// </summary>
public sealed class CarPrefabLoader( string carDirRel, string mainKn5Rel ) : ResourceLoader<GameMount>
{
	const float Meter = 39.37f;

	static Vector3 ToSandboxPosition( float[] v ) => new Vector3( -v[2], -v[0], v[1] ) * Meter;
	static Vector3 ToSandboxPosition( Vector3 v ) => new Vector3( -v.z, -v.x, v.y ) * Meter;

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
		if ( corners.Count == 0 ) return null;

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
			var bodyGo = new GameObject( true, "Body" ) { Parent = root };
			var bodyRenderer = bodyGo.AddComponent<ModelRenderer>();
			bodyRenderer.Model = bodyModel;
			var bodyPhysics = bodyGo.AddComponent<ModelPhysics>();
			bodyPhysics.Model = bodyModel;
			var hubTotal = data.HubMassFront * 2 + data.HubMassRear * 2;

			var acCar = root.AddComponent<AcCar>();
			acCar.Data = data;
			acCar.BodyObject = bodyGo;
			acCar.SeatLocal = data.DriverEyes is not null
				? ToSandboxPosition( data.DriverEyes )
				: new Vector3( 0f, 0f, 43f );

			var wheelObjects = new List<GameObject>();
			foreach ( var (corner, hub) in corners )
			{
				var front = corner.Contains( 'F' );
				var radius = front ? data.TyreRadiusFront : data.TyreRadiusRear;
				var hubMass = front ? data.HubMassFront : data.HubMassRear;
				var wheelModel = Model.Load( $"mount://{Host.Ident}/{GameMount.WheelModelPath( mainKn5Rel, corner )}" );

				var wheelGo = new GameObject( true, $"Wheel_{corner}" )
				{
					Parent = root,
					WorldPosition = ToSandboxPosition( hub ),
				};
				wheelGo.AddComponent<ModelRenderer>().Model = wheelModel;
				var wheelPhysics = wheelGo.AddComponent<ModelPhysics>();
				wheelPhysics.Model = wheelModel;

				var joint = wheelGo.AddComponent<WheelJoint>();
				joint.AnchorBody = bodyGo;
				joint.Body = wheelGo;
				joint.EnableSuspension = true;
				joint.EnableSuspensionLimit = true;
				var travel = (front ? data.SuspensionTravelFront : data.SuspensionTravelRear) * Meter;
				joint.SuspensionLimits = new Vector2( -travel, travel );
				var cornerMass = data.Mass / 4f + hubMass;
				var spring = front ? data.SpringRateFront : data.SpringRateRear;
				joint.SuspensionHertz = Math.Clamp( MathF.Sqrt( Math.Max( spring, 1f ) / Math.Max( cornerMass, 1f ) ) / (2f * MathF.PI), 2f, 20f );
				joint.SuspensionDampingRatio = 0.7f;
				if ( front )
				{
					joint.EnableSteering = true;
					joint.EnableSteeringLimit = true;
					joint.SteeringLimits = new Vector2( -data.SteerLockDeg, data.SteerLockDeg );
					joint.MaxSteeringTorque = 100000f;
				}
				joint.EnableSpinMotor = true;

				wheelObjects.Add( wheelGo );
				switch ( corner )
				{
					case "LF": acCar.JointLF = joint; break;
					case "RF": acCar.JointRF = joint; break;
					case "LR": acCar.JointLR = joint; break;
					case "RR": acCar.JointRR = joint; break;
				}
			}
			acCar.WheelObjects = wheelObjects.ToArray();

			var pressable = root.AddComponent<AcCarPressable>();
			pressable.Car = acCar;
		}

		return builder.Create();
	}
}
