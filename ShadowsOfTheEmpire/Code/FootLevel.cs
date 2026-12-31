using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShadowsOfTheEmpire;

// Traversal, inspection and opt-in city campaign. Train (08) has a different scene graph and moving
// reference frame. Flight, bike, cutscene and Echo scenes have separate owners.
internal sealed class FootLevel( int number, string title, bool inspection = false, bool campaign = false ) : FootScene
{
	protected override Texture GetThumbnail() => Host.MissionArt( number );

	public override string Title => campaign ? title + " [Jedi campaign]" : inspection ? title + " [Inspection]" : title;
	// The mount already owns this loader. A second static reference can
	// outlive scene instances or point at a retired loader after remount.
	internal const string FreighterA = "mount://sote/maps/space_freighter_a_campaign.scene";
	internal const string FreighterB = "mount://sote/maps/space_freighter_b_campaign.scene";
	internal LevelData.SuprosaExit FreighterExit { get; private set; }
	internal const string FreighterC = "mount://sote/maps/space_freighter_c_campaign.scene";
	internal const string SewerMap = "mount://sote/maps/sewer_campaign.scene";
	internal const string PalaceA = "mount://sote/maps/xizor_palace_campaign.scene";
	internal const string PalaceB = "mount://sote/maps/xizor_palace_b_campaign.scene";
	internal static FootLevel For( int level )
	{
		string path = level switch { 20 => FreighterA, 21 => FreighterB, 22 => FreighterC, 25 => SewerMap, 26 => PalaceA, 27 => PalaceB, _ => null };
		return path == null ? null : Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( path ) as FootLevel;
	}
	static FootLevel Sewer => For( 25 );
	internal LevelData.Flyby Escape { get; private set; }
	internal Model[][] Cargo { get; private set; }
	internal LevelData.Rig[] PalaceRigs { get; private set; }
	internal LevelData.SewerPatrol[] Patrols => patrols;
	internal LevelData.SewerData Scripts => controls;
	LevelData.SwimData swimmers;
	internal static LevelData.SwimData Swimmers => Sewer?.swimmers;
	LevelData.SewerData controls;
	LevelData.Rig soldier;
	LevelData.SewerPatrol[] patrols;
	LevelData.GladiatorData gladiator;
	internal static LevelData.GladiatorData Gladiator => For( 27 )?.gladiator;
	internal static LevelData.SewerData Controls => Sewer?.controls;
	internal static LevelData.Rig SewerRig => Sewer?.soldier;
	readonly List<Resource> resources = new();

	internal static IEnumerable<(int Number, string Path, string Title)> Sections()
	{
		yield return (20, "space_freighter_a", "9a. Space Freighter");
		yield return (21, "space_freighter_b", "9b. Space Freighter");
		yield return (22, "space_freighter_c", "9c. Space Freighter");
		yield return (25, "sewer_campaign", "10. Sewer");
		yield return (26, "xizor_palace_campaign", "11a. Xizor Palace");
		yield return (27, "xizor_palace_b_campaign", "11b. Xizor Palace");
	}

	protected override void ReleaseLevel()
	{
		FreighterExit = null;
		controls = null;
		Escape = null;
		Cargo = null;
		PalaceRigs = null;
		soldier = null;
		patrols = null;
		swimmers = null;
		gladiator = null;
		resources.Clear();
	}

	protected override void BuildLevel()
	{
		using var data = Host.OpenData( $"DATA{number:D2}.DLL" );
		using var executable = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var regions = level.ReadRegions();
		bool freighter = campaign && number is 20 or 21 or 22;
		var name = freighter ? $"sote/freighter{number}_campaign" : campaign ? $"sote/city{number}_campaign" : inspection ? $"sote/city{number:D2}" : $"sote/foot{number:D2}";
		// Stage resources locally so a failed decode cannot retain a partial bank.
		var staged = new List<Resource>();
		var pictures = new PcPictures( executable );
		var meshes = new PcMeshes( level, pictures, name, staged ) { CityInspection = inspection || (campaign && !freighter) };
		var start = level.PlayerStart();
		var world = BuildWorld( number, level, regions, meshes, staged, name, campaign, campaign && number == 25 ? [142,143,151,152] : null );
		// MapInstance drops guest Snapshot roots during a live swap. Build native assets locally.
		world.NetworkMode = NetworkMode.Never;
		if ( freighter )
		{
			var music = world.AddComponent<CityMusic>( false );
			music.Track = 9;
			var section = level.ReadSuprosaExit( number, regions );
			level.BuildCityMotion( regions, meshes, world, name, true, staged, number );
			var mission = world.AddComponent<SuprosaMission>();
			mission.Level = number;
			var combat = new GameObject( true, $"Freighter encounter {number}" ) { Parent = world }.AddComponent<EchoEncounter>();
			combat.Level = number;
			combat.Campaign = true;
			combat.Impacts = level.BuildImpacts( meshes, name );
			combat.Bolt = level.BuildBolt( meshes, $"{name}/bolt" );
			PalaceRigs = new LevelData.Rig[2];
			level.BuildCityActors( number, pictures, meshes, world, name, combat, PalaceRigs );
			patrols = level.BuildCityPatrols( number, world, combat, meshes, name );
			if ( number == 22 )
			{
				Escape = level.GallFlight( meshes, name, true );
				Cargo = level.BuildCargo( world, meshes, name );
				level.BuildLoader( world, combat, meshes );
			}
			FreighterExit = section;
			music.Enabled = true;
		}
		else if ( campaign )
		{
			if ( number is not (25 or 26 or 27) ) throw new InvalidDataException();
			var combat = new GameObject( true, $"City encounter {number}" ) { Parent = world }.AddComponent<EchoEncounter>();
			combat.Level = number;
			combat.Campaign = true;
			combat.Impacts = level.BuildImpacts( meshes, name );
			combat.Bolt = level.BuildBolt( meshes, $"{name}/bolt" );
			if ( number == 25 ) world.AddComponent<CityWater>().Flow = level.CityFlow();
			level.BuildCityMotion( regions, meshes, world, name, true, staged, number );
			level.BuildCityObjects( number, meshes, world, name, true );
			controls = level.BuildSewerScripts( world, number );
			if ( number == 25 )
			{
				soldier = level.BuildCityActors( number, pictures, meshes, world, name, combat );
				level.BuildSewerWater( world );
				patrols = level.BuildSewerPatrols( world, combat );
				swimmers = level.BuildSewerCreatures( world, meshes, name );
			}
			else
			{
				world.AddComponent<JetPickup>().IssueOnEntry = true;
				PalaceRigs = new LevelData.Rig[6];
				level.BuildCityActors( number, pictures, meshes, world, name, combat, PalaceRigs );
				patrols = level.BuildPalacePatrols( number, world, combat );
				if ( number == 27 ) gladiator = level.BuildGladiator( world, combat, meshes, name, executable );
			}
			var music = world.AddComponent<CityMusic>( false );
			music.Track = number == 25 ? 10 : 11;
			music.Enabled = true;
		}
		if ( number is 14 or 15 ) world.AddComponent<GallMusic>();
		if ( inspection )
		{
			if ( number == 25 ) world.AddComponent<CityWater>().Flow = level.CityFlow();
			level.BuildCityMotion( regions, meshes, world, name, number: number );
			level.BuildCityObjects( number, meshes, world, name );
			level.BuildCityActors( number, pictures, meshes, world, name );
			var music = world.AddComponent<CityMusic>( false );
			music.Track = number == 25 ? 10 : 11;
			music.Enabled = true;
		}
		var point = FootWorld.Spawn( start, world, $"{title} start", meshes.Units );
		if ( number is 14 or 15 )
		{
			point.AddComponent<GallArrival>();
			level.JetStation( world, number );
		}
		if ( campaign ) point.AddComponent<GallArrival>();
		resources.AddRange( staged );
	}
}

internal static class FootWorld
{
	internal static GameObject Build( LevelData level, LevelData.Region[] regions, PcMeshes meshes,
		List<Resource> resources, string name, string title, bool scriptedFloors, HashSet<int> movingFloors, bool gallB, int section, LevelData.Control[] panels, SurfaceLight.Builder light )
	{
		// Moving platform caps are installed by EchoBase. Leave the
		// surrounding terrain and shaft walls in the static world.
		// Split untagged floors for pickup queries without adding new fog triggers.
		var visible = new HashSet<int>();
		var solid = new HashSet<int>();

		foreach ( var region in regions )
		{
			visible.UnionWith( level.GeometryFor( region, 9 ) );
			solid.UnionWith( level.GeometryFor( region, 3 ) );
		}
		if ( visible.Count == 0 || solid.Count == 0 ) throw new InvalidDataException( "Missing on-foot surfaces" );

		var collision = new PcCollision( level, meshes.Units );
		collision.IndexWorld( visible );
		light.Add( visible.Select( id => new LevelData.Part( id, LevelData.Basis.Identity ) ) );
		if ( panels != null )
			foreach ( var control in panels )
				if ( control?.Panel is { Record: >= 0 } panel && !visible.Remove( panel.Record ) )
					throw new InvalidDataException( "Missing switch surface" );
		// DATA22 282 is the invisible collision sheet across the recessed
		// switch. 49E380 tests the moving cover and tag 18 through this
		// sheet. Keep its physical surface independent of the use ray.
		bool recess = scriptedFloors && section == 22;
		foreach ( int record in solid )
			if ( !recess || record != 282 ) collision.AddWorld( record, false );
		var pits = new HashSet<int>();
		void AddFloor( LevelData.Region region )
		{
			foreach ( int record in level.GeometryFor( region, 1 ) )
			{
				if ( !solid.Add( record ) ) throw new InvalidDataException( "Ambiguous PC floor" );
				if ( PitFloor.IsBottom( section, record ) ) pits.Add( record );
				else collision.AddWorld( record, true );
			}
		}
		if ( collision.Empty ) throw new InvalidDataException( "Empty on-foot collision" );

		// Hide/Show (44E6FE/44E9DC) address the static region separately
		// from HidM/ShoM. These three tag-9 sets have no shared records.
		var world = new GameObject( true, title );
		if ( meshes.CityInspection || scriptedFloors && section is 20 or 21 or 22 ) level.BuildCityPanels( regions, meshes, world, name, visible, scriptedFloors );
		if ( gallB )
		{
			foreach ( int id in new[] { 11, 6, 8, 7, 5 } )
				visible.Remove( level.GallScreen( regions[id], meshes, world, name ) );
			foreach ( int id in new[] { 37, 73, 94 } )
			{
				var records = level.GeometryFor( regions[id], 9 ).Distinct().ToArray();
				visible.ExceptWith( records );
				var obj = new GameObject( true, $"Gall region {id}" ) { Parent = world };
				obj.AddComponent<GallRegion>().Region = id;
				obj.AddComponent<ModelRenderer>().Model = meshes.BuildModel( $"{name}/region{id}",
					records.Select( j => new LevelData.Part( j, LevelData.Basis.Identity ) ) );
			}
		}
		var model = meshes.BuildModel( name, visible.Select( id => new LevelData.Part( id, LevelData.Basis.Identity ) ) );
		world.Tags.Add( "world" );
		world.AddComponent<ModelRenderer>().Model = model;
		void Install( GameObject target, string path )
		{
			var physics = collision.Build( path );
			resources.Add( physics );
			var collider = target.AddComponent<PhysicsCollider>( false );
			collider.Static = true;
			collider.Physics = physics;
			collider.Enabled = true;
		}
		Install( world, $"{name}.vphys" );
		if ( recess )
		{
			if ( !solid.Contains( 282 ) || !level.GeometryFor( regions[74], 3 ).Contains( 282 ) )
				throw new InvalidDataException( "Missing panel recess" );
			collision.AddWorld( 282, false );
			var sheet = new GameObject( true, "Suprosa panel recess" ) { Parent = world };
			sheet.Tags.Add( "world" );
			Install( sheet, $"{name}/recess.vphys" );
			sheet.AddComponent<SewerUse>().Panel = world.Children.Single( child => child.GetComponent<CityPanel>() is { Region: 73 } );
		}
		foreach ( var region in regions )
		{
			if ( movingFloors?.Contains( region.Id ) == true ) continue;
			AddFloor( region );
			if ( collision.Empty ) continue;
			var floor = new GameObject( true, $"Echo floor {region.Id}" ) { Parent = world };
			floor.Tags.Add( "world" );
			floor.Tags.Add( "sote_pickup_floor" );
			if ( scriptedFloors || region.Tags.Contains( 11 ) ) floor.AddComponent<EchoFloor>().Region = region.Id;
			else floor.AddComponent<PickupFloor>().Region = region.Id;
			Install( floor, $"{name}/floor{region.Id}.vphys" );
		}
		if ( pits.Count > 0 )
		{
			foreach ( int record in pits ) collision.AddWorld( record, true );
			var bottom = new GameObject( true, "PC pit floor" ) { Parent = world };
			bottom.Tags.Add( "world" );
			bottom.AddComponent<PitFloor>();
			Install( bottom, $"{name}/pit.vphys" );
		}
		return world;
	}

	internal static GameObject Spawn( (Vector3 Position, float Heading) start, GameObject world, string title, float units = PcMeshes.Scale )
	{
		var spawn = new GameObject( true, title ) { Parent = world };
		spawn.LocalPosition = start.Position * units;
		spawn.LocalRotation = Rotation.FromYaw( start.Heading + 90 );
		spawn.AddComponent<SpawnPoint>();
		return spawn;
	}
}
