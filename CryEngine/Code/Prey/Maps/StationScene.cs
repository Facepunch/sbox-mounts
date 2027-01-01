using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;

namespace Prey.Maps;

/// <summary>An area of Talos I as a map.</summary>
internal sealed class StationScene( string title, StationArea[] areas ) : SceneLoader<PreyGameMount>
{
	public override string Title => title;

	/// <summary>What the list of maps shows for it: a picture that's in the mount's own Assets folder, named after the map.</summary>
	protected override Texture GetThumbnail()
	{
		string path = $"mounts/{PreyGameMount.Id}/maps/{(Whole ? "talos" : areas[0].Id)}.png";
		if ( !FileSystem.Mounted.FileExists( path ) )
			return null;
		// This one is thrown away along with the mount, so it can't be one that others share
		using var picture = Bitmap.CreateFromBytes( FileSystem.Mounted.ReadAllBytes( path ).ToArray() );
		return picture?.ToTexture();
	}

	bool Whole => areas.Length > 1;
	List<StationLevel> levels;
	readonly List<string> registered = new();
	long readTime, prepareTime, modelTime;

	/// <summary>How many threads read models and textures.</summary>
	const int Workers = 8;

	protected override void OnSceneUnloaded()
	{
		StationWorld.Building.SetTarget( null );
		foreach ( var key in registered )
			StationWorld.Registry.Remove( key );
		registered.Clear();
	}

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		// One that's being spawned is done with first, as the two would get in each other's way
		await host.Talos.Stop();
		host.Station.Materials.MaxSize = Whole ? StationMaterials.Small : StationMaterials.Large;
		var clock = Stopwatch.StartNew();
		var read = new List<StationLevel>();
		foreach ( var task in areas.Select( area => GameTask.RunInThreadAsync( () => StationLoader.Read( host, area, Whole ) ) ).ToArray() )
		{
			if ( await task is { } level )
				read.Add( level );
		}
		levels = read;
		readTime = clock.ElapsedMilliseconds;

		// Everything's textures are read by many threads at once, and only then made into models by this one
		await StationLoader.Prepare( host, read, Workers, host.Sky.Prepare() );
		if ( Whole )
			await StationLoader.FindBlocks( host, read );
		prepareTime = clock.ElapsedMilliseconds - readTime;
		await StationLoader.Make( host, read, 30 );
		host.Station.Forget();
		modelTime = clock.ElapsedMilliseconds - readTime - prepareTime;
		return await base.LoadAsync();
	}

	protected override void BuildScene()
	{
		StationWorld.Building.SetTarget( Game.ActiveScene );
		Game.ActiveScene.NavMesh.DeferGeneration = true;
		levels ??= areas.Select( x => StationLoader.Read( Host, x, Whole ) ).Where( x => x is not null ).ToList();

		var spots = new List<Vector3>();
		StationLevel first = null;
		foreach ( var level in levels )
		{
			var start = level.Starts.FirstOrDefault( x => x.Name.Equals( level.Area.Start, StringComparison.OrdinalIgnoreCase ) );
			if ( start.Name is null || spots.Count > 0 )
				continue;
			var spawn = new GameObject( true, "Player Start" ) { WorldPosition = start.Position + Vector3.Up * 4, WorldRotation = Rotation.FromYaw( start.Yaw ) };
			spawn.AddComponent<SpawnPoint>();
			spots.Add( start.Position );
			first = level;
		}

		foreach ( var level in levels )
		{
			var key = $"{RelativePath}|{level.Area.Id}";
			StationWorld.Registry[key] = new StationWorld.Data( level, spots, Host, Whole, level == first );
			registered.Add( key );
			var root = new GameObject( true, level.Area.Title );
			var world = root.AddComponent<StationWorld>( false );
			world.Key = key;
			world.Enabled = true;
		}

		Light();
		Log.Info( $"Prey map {title}: {levels.Sum( x => x.Models.Count )} models ({levels.SelectMany( x => x.Models ).Select( x => x.Model ).Distinct().Count()} different), {levels.Sum( x => x.Lamps.Count )} lamps, {levels.Sum( x => x.Rooms.Count )} rooms; read in {readTime} ms, their models and textures in {prepareTime} ms, made in {modelTime} ms" );
		levels = null;
	}

	/// <summary>Space around the station. All its light comes from the station's own lamps and reflections.</summary>
	static void Light()
	{
		var world = new GameObject( true, "Space" );
		var sky = world.AddComponent<SkyBox2D>();
		sky.SkyIndirectLighting = false;
		world.AddComponent<StationSky>();
		var volume = world.AddComponent<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		volume.Priority = 10;
		var bloom = world.AddComponent<Bloom>();
		bloom.Strength = 0.2f;
		bloom.Threshold = 1.3f;
	}

	public static void Register( PreyGameMount host, MountContext context )
	{
		var there = StationArea.All.Where( x => host.Files.HasArchive( x.Archive ) ).ToArray();
		foreach ( var area in there )
			context.Add( ResourceType.Scene, $"maps/{area.Id}.scene", new StationScene( area.Title, new[] { area } ) );
		if ( there.Length > 1 )
			context.Add( ResourceType.Scene, "maps/talos.scene", new StationScene( "Talos I (whole station)", there ) );
	}
}
