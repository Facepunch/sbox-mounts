using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

// Neither the flight lab nor a
// standalone snowspeeder owns terrain or any part of the battle lifetime.
internal sealed class HothLevel : LitScene
{
	internal const string Campaign = "mount://sote/maps/hoth_campaign.scene";
	protected override Texture GetThumbnail() => Host.MissionArt( 3 );
	public override string Title => "1. Battle on Hoth";
	internal HothGround Ground { get; private set; }
	internal LevelData.ScoutAssets Scouts { get; private set; }
	internal LevelData.Battery Battery { get; private set; }
	internal LevelData.RivalData.Node[] FlightPath { get; private set; }
	internal LevelData.HothWave[] Waves { get; private set; }
	internal string[][] Messages { get; private set; }
	List<Resource> resources;

	protected override void BuildScene()
	{
		using var input = Host.OpenData( "DATA03.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( input );
		var waves = level.ReadHothWaves();
		var messages = level.HothMessages();
		var ground = level.ReadHothGround();
		var (terrain, generator) = level.HothLandscape();
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/hoth", staged );
		var scouts = level.BuildScouts( meshes );
		var battery = level.ReadBattery( meshes );
		var path = level.ReadWingPath();
		var light = new SurfaceLight.Builder( level, meshes.Units );
		light.Add( terrain.Where( p => p.Record is not (0 or 17) ) );
		var snow = meshes.BuildModel( "sote/hoth/landscape", terrain );
		var shield = meshes.BuildModel( "sote/hoth/generator", generator );
		var collision = new PcCollision( level, meshes.Units );
		ground.Triangles( collision.AddGroundTriangle );
		var physics = collision.Build( "sote/hoth/ground.vphys" );
		staged.Add( physics );

		var root = new GameObject( true, Title ) { NetworkMode = NetworkMode.Never };
		root.Tags.Add( "world" );
		root.AddComponent<ModelRenderer>().Model = snow;
		var collider = root.AddComponent<PhysicsCollider>( false );
		collider.Static = true;
		collider.Physics = physics;
		collider.Enabled = true;
		var generatorObject = new GameObject( root, true, "Shield generator" );
		generatorObject.AddComponent<ModelRenderer>().Model = shield;
		var emplacement = battery.Positions[3];
		var volume = generatorObject.AddComponent<HullCollider>( false );
		volume.Type = HullCollider.PrimitiveType.Cylinder;
		volume.Center = emplacement.Pose.Position + Vector3.Up * (emplacement.Height * PcMeshes.Scale / 2);
		volume.Height = emplacement.Height * PcMeshes.Scale;
		volume.Radius = emplacement.Radius * PcMeshes.Scale;
		volume.Enabled = true;
		var start = new GameObject( root, true, "Spdr 0" );
		start.LocalTransform = HothMission.StartPose( waves[0] );
		start.AddComponent<SpawnPoint>();
		var mission = root.AddComponent<HothMission>();
		mission.Source = Path;
		mission.Level = this;
		InstallLight( root, light );
		resources = staged;
		Scouts = scouts;
		Battery = battery;
		FlightPath = path;
		Ground = ground;
		Messages = messages;
		Waves = waves;
	}

	protected override void ReleaseScene()
	{
		Messages = null;
		Waves = null;
		Scouts = null;
		Battery = null;
		FlightPath = null;
		Ground = null;
		resources = null;
	}
}

internal sealed partial class LevelData
{
	internal string[][] HothMessages()
	{
		int table = Pointer( header + 56 );
		var messages = new string[19][];
		for ( int i = 8; i <= 18; ++i )
		{
			int start = Pointer( table + i*4 );
			var bytes = Slice( start, 256 );
			int end = bytes.IndexOf( (byte)0 );
			Require( end > 0 && bytes.StartsWith( "~o~c"u8 ) );
			messages[i] = System.Text.Encoding.ASCII.GetString( bytes[..end] )
				.Replace( "~o", "" ).Replace( "~c", "" ).Split( "~n" );
		}
		return messages;
	}

	internal (List<Part> Terrain, List<Part> Generator) HothLandscape()
	{
		int root = Pointer( Pointer( header + 64 ) );
		Require( NodeInfo( root ) == (28, 14) );
		int list = Pointer( root + 16 );
		List<Part> Branch( int index ) => DetailParts( Pointer( list + index * 4 ) );
		var terrain = Branch( 0 );
		terrain.AddRange( Branch( 1 ) );
		var generator = Branch( 12 );
		Require( terrain.Select( p => p.Record ).OrderBy( x => x ).SequenceEqual( Enumerable.Range( 0, 34 ) ) );
		Require( generator.Select( p => p.Record ).SequenceEqual( Enumerable.Range( 519, 23 ) ) );
		return (terrain, generator);
	}
}
