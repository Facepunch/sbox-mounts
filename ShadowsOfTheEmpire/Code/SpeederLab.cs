using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal Part[] SpeederParts()
	{
		var groups = ReadGroups();
		var spdr = groups.Single( x => x.Type == 0x53706472 );
		Require( spdr.Count == 4 && spdr.Stride == 604 );
		int p = objectOrigin + spdr.Offset;
		Require( Big( p + 108 ) == 1 && Big( p + 172 ) == 0x0100004a );
		var root = ReadRoot( Big( p + 172 ), Position( p + 4, true ) );
		Require( NodeInfo( root.Node ) == (20,3) );
		int list = Pointer( root.Node + 16 );
		int active = Pointer( list );
		Require( (uint)Word( active ) >> 24 == 255 && Word( Pointer( list + 4 ) ) == 0x5064
			&& Word( Pointer( list + 8 ) ) == 0x5064 );
		var parts = DetailParts( active );
		Require( parts.Count == 29 && parts.Select( x => x.Record ).SequenceEqual( Enumerable.Range( 38, 29 ) ) );
		// Bake PC +Y forward into Sandbox +X so preview and live bounds agree.
		var basis = new Basis( -Vector3.Left, Vector3.Forward, Vector3.Up, Vector3.Zero );
		return parts.Select( part => new Part( part.Record, basis.Compose( part.Matrix ) ) ).ToArray();
	}

	internal (Model Hull, Model Beam, int Shots, Model Cable, Model Body, SpeederPanel[] Panels) LoadSpeeder( PcMeshes meshes )
	{
		var parts = SpeederParts();
		var hull = meshes.BuildModel( "sote/spdr/pilot", parts );
		var body = meshes.BuildModel( "sote/spdr/body", parts.Take(25) );
		var panels = new SpeederPanel[4];
		// 4790B5: saved nodes 80,78,76,75 in +B4 order. Keep the canted
		// upper hinges in the saved basis and rotate about its local X.
		for ( int i = 0; i < 4; i++ )
		{
			var (record, matrix) = parts[28-i];
			var model = meshes.BuildModel( $"sote/spdr/panel{record}",
				[new Part( record, matrix with { Origin = Vector3.Zero } )] );
			panels[i] = new( model, matrix.Origin * PcMeshes.Scale, matrix.X.Normal );
		}
		var groups = ReadGroups();
		var blst = groups.Single( x => x.Type == 0x426c7374 );
		Require( blst.Count == 72 && blst.Stride == 184 );
		var indices = Enumerable.Range( 0, blst.Count ).Where( i =>
			Big( objectOrigin + blst.Offset + i * blst.Stride + 92 ) == 0 ).ToArray();
		Require( indices.Length == 30 && indices[0] == 10 );
		var shot = ReadRoot( Big( objectOrigin + blst.Offset + blst.Stride * indices[0] + 140 ), default );
		int shotRecord = ModelGeometry( shot ).Single();
		Require( shotRecord == 35 );
		return (hull, meshes.BuildModel( "sote/spdr/shot", [new Part( shotRecord, Basis.Identity )] ), indices.Length,
			meshes.BuildModel( "sote/spdr/cable", [new Part( ModelGeometry( ReadRoot(
				Big( objectOrigin + blst.Offset + 40 * blst.Stride + 140 ), default ) ).Single(), Basis.Identity )] ), body, panels);
	}
}

// Isolated Sandbox test fixture, not the Battle of Hoth map.
internal sealed class SpeederLab : SceneLoader<GameMount>
{
	public override string Title => "Snowspeeder • Flight test";
	protected override void BuildScene()
	{
		var asset = SpeederAssets.Current() ?? throw new InvalidOperationException( "Missing snowspeeder model" );
		var cube = Model.Load( "models/dev/box.vmdl" );
		void Block( string name, Vector3 p, Vector3 size, Color color )
		{
			var obj = new GameObject( true, name ) { NetworkMode = NetworkMode.Never };
			obj.Tags.Add( "world" );
			obj.WorldPosition = p;
			obj.AddComponent<BoxCollider>().Scale = size;
			var child = new GameObject( true, "Surface" ) { Parent = obj };
			child.LocalPosition = Vector3.Zero;
			child.LocalScale = size / cube.Bounds.Size;
			var renderer = child.AddComponent<ModelRenderer>();
			renderer.Model = cube;
			renderer.Tint = color;
		}
		Block( "Flight deck", new Vector3(0,0,-32), new Vector3(60000,60000,64), new Color(0.71f,0.84f,0.95f) );
		for ( int i = -4; i <= 4; i++ )
		{
			for ( int sign = -1; sign <= 1; sign += 2 )
			{
				var at = new Vector3( i * 4800, 4200 * sign, 450 );
				Block( "Pylon", at, new Vector3( 180,180,900 ), new Color(0.14f,0.3f,0.43f) );
				Block( "Beacon", at + Vector3.Up * 500, new Vector3( 180,180,100 ), new Color(1,0.24f,0.02f) );
			}
		}
		var sun = new GameObject( true, "Sun" ) { NetworkMode = NetworkMode.Never };
		sun.WorldRotation = Rotation.From( new Angles( 55, 35, 0 ) );
		sun.AddComponent<DirectionalLight>().LightColor = Color.White * 2;
		var start = new GameObject( true, "Flight start" ) { NetworkMode = NetworkMode.Never };
		start.WorldPosition = new Vector3( -116, -135, 4 );
		start.WorldRotation = Rotation.FromYaw( 50 );
		start.AddComponent<SpawnPoint>();
		start.AddComponent<MapLoadout>();
		var ship = new GameObject( false, "Snowspeeder" ) { NetworkMode = NetworkMode.Never };
		ship.WorldPosition = Vector3.Up * -asset.Hull.Bounds.Mins.z;
		ship.AddComponent<Snowspeeder>();
		var range = new GameObject( true, "Flight test range" ) { NetworkMode = NetworkMode.Never }.AddComponent<SpeederRange>();
		range.Template = ship;
		var target = new GameObject( true, "AT-AT" ) { NetworkMode = NetworkMode.Object };
		target.WorldPosition = new Vector3( 6000, 860, 0 );
		target.WorldRotation = Rotation.FromYaw( 90 );
		target.AddComponent<WalkerTowTarget>();
		target.AddComponent<HothWalker>();
	}
}

// Range-only lifecycle. The disabled template carries only the controller.
// A destroyed craft is retired completely before another seat becomes available.
public sealed class SpeederRange : Component
{
	[Property] public GameObject Template { get; set; }
	GameObject active;
	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || active.IsValid() || !Template.IsValid() ) return;
		active = Template.Clone();
		active.Name = "Snowspeeder";
		// The local range and its disabled template never cross the wire.
		active.NetworkMode = NetworkMode.Object;
		active.WorldTransform = Template.WorldTransform;
		if ( !Networking.IsActive ) active.Enabled = true;
		else if ( !active.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
			active.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( active.IsValid() ) active.Destroy();
		active = null;
	}
}
