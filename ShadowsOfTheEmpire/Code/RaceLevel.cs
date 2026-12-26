using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class RaceLevel : LitScene
{
	protected override Texture GetThumbnail() => Host.MissionArt( 17 );

	internal const string RacePath = "mount://sote/maps/swoop_campaign.scene";
	internal static RaceLevel Current => Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( RacePath ) as RaceLevel;
	public override string Title => "7. Speeder Bike Chase [Jedi campaign]";
	internal static LevelData.RaceData RaceWorldData => Current?.source;
	internal LevelData.RivalData Rivals { get; private set; }
	LevelData.RaceData source;
	List<Resource> resources;

	protected override void BuildScene()
	{
		using var input = Host.OpenData( "DATA17.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( input );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/race", staged );
		var root = new GameObject( true, Title );
		// MapInstance drops guest Snapshot roots during a live swap. Build native assets locally.
		root.NetworkMode = NetworkMode.Never;
		var race = root.AddComponent<RaceMission>();
		new GameObject( true, "Race presentation" ) { NetworkMode = NetworkMode.Object }.AddComponent<RaceMotion>();
		var light = new SurfaceLight.Builder( level, meshes.Units );
		var tiles = new Dictionary<int, List<LevelData.Part>>();
		var world = level.BuildRaceWorld( root, meshes, staged, (shared, placement) =>
		{
			if ( !tiles.TryGetValue( shared, out var parts ) ) tiles[shared] = parts = level.DetailParts( shared );
			light.Add( parts.Select( p => new LevelData.Part( p.Record, placement.Compose( p.Matrix ) ) ) );
		} );
		race.Bikes = level.BuildRaceBikes( root, meshes );
		// Leave the authored Bike 0 pose for the parked swoop. The right
		// shoulder is flat in sector zero and clear of the saddle hull.
		var start = race.Bikes[0];
		var spawn = new GameObject( root, true, "Mos Eisley walk-up" );
		spawn.LocalPosition = start.LocalPosition + start.LocalRotation.Right * 48 - Vector3.Up * 22;
		spawn.LocalRotation = Rotation.LookAt( start.LocalRotation.Left * 48 - Vector3.Up * 40 );
		spawn.AddComponent<SpawnPoint>();
		spawn.AddComponent<GallArrival>();
		var rivals = level.ReadRivals();
		InstallLight( root, light );
		Rivals = rivals;
		source = world;
		resources = staged;
	}

	protected override void ReleaseScene()
	{
		source = null;
		Rivals = null;
		resources = null;
	}
}

internal sealed partial class LevelData
{
	internal GameObject[] BuildRaceBikes( GameObject root, PcMeshes meshes, Model[] menu = null )
	{
		var bikes = ReadGroups().Single( g => g.Type == 0x42696b65 );
		Require( bikes.Count == 11 && bikes.Stride == 328 && meshes.Units == PcMeshes.SwoopScale );
		var result = new GameObject[11];
		var models = new Dictionary<int, Model>();
		var basis = new Basis( -Vector3.Left, Vector3.Forward, Vector3.Up, default );
		for ( int i = 0; i < result.Length; ++i )
		{
			int p = objectOrigin + bikes.Offset + i*bikes.Stride;
			var obj = result[i] = menu != null ? null : new GameObject( root, true, i == 0 ? "Mos Eisley start" : $"Swoop rival {i}" );
			if ( menu == null )
			{
				obj.LocalPosition = Position( p+4, true ) * meshes.Units;
				obj.LocalRotation = Rotation.LookAt( Position( p+44, true ), Position( p+60, true ) );
				if ( i == 0 ) continue;
				obj.Enabled = false;
			}
			else if ( i == 0 ) continue;
			int node = ReadRoot( Big( p+244 ), default ).Node;
			Require( NodeInfo( node ).Count == 1 );
			int shared = Pointer( Pointer( node+16 ) );
			if ( !models.TryGetValue( shared, out var model ) )
			{
				var parts = DetailParts( shared );
				Require( parts.Count > 0 && parts.All( x => x.Record is >= 1025 and <= 1079 ) );
				model = meshes.BuildModel( menu == null ? $"sote/race/bike{i}" : $"sote/npcs/gang/bike{i}", parts.Select( x => new Part( x.Record, basis.Compose( x.Matrix ) ) ) );
				models.Add( shared, model );
			}
			if ( menu != null ) menu[i-1] = model;
			else obj.AddComponent<ModelRenderer>().Model = model;
		}
		return result;
	}
}
