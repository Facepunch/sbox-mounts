using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using Numerics = System.Numerics;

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
		host.Station.Materials.MaxSize = Whole ? StationMaterials.Small : StationMaterials.Large;
		var clock = Stopwatch.StartNew();
		var read = new List<StationLevel>();
		foreach ( var task in areas.Select( area => GameTask.RunInThreadAsync( () => Read( host, area ) ) ).ToArray() )
		{
			if ( await task is { } level )
				read.Add( level );
		}
		levels = read;
		readTime = clock.ElapsedMilliseconds;

		// Everything's textures are read by many threads at once, and only then made into models by this one
		var needed = read.SelectMany( x => x.Models.Select( y => (y.Model, x.Own) ) ).GroupBy( x => x.Model ).Select( x => x.First() ).ToArray();
		var jobs = needed.Select( x => (Action)(() => host.Station.Prepare( x.Model, x.Own )) )
			.Concat( (read.Any( x => x.Models.Any( y => y.Breaks ) ) ? StationModels.Shards : Array.Empty<ModelKey>()).Select( x => (Action)(() => host.Station.Prepare( x, null )) ) )
			.Concat( read.SelectMany( x => x.Doors ).Where( x => x.Opens is not null || x.Closes is not null ).DistinctBy( x => (x.Model, x.Opens) ).Select( x => (Action)(() => host.Station.PrepareDoor( x.Model, x.Opens, x.Closes )) ) )
			.Concat( read.SelectMany( x => x.Decals ).Select( x => x.Material ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (Action)(() => host.Station.Materials.Prepare( x, 0 )) ) )
			.Concat( read.SelectMany( x => x.Probes ).Select( x => x.Texture ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (Action)(() => host.Probes.Prepare( x, StationWorld.ProbeSize )) ) )
			.Concat( host.Sky.Prepare() )
			.ToArray();
		int next = -1;
		var workers = Enumerable.Range( 0, Workers ).Select( _ => GameTask.RunInThreadAsync( () =>
		{
			for ( int i; (i = System.Threading.Interlocked.Increment( ref next )) < jobs.Length; )
				jobs[i]();
			return true;
		} ) ).ToArray();
		foreach ( var worker in workers )
			await worker;

		if ( Whole && read.Any( x => x.Area.Id == StationArea.Exterior ) )
		{
			foreach ( var work in read.Select( level => GameTask.RunInThreadAsync( () =>
			{
				level.FindBlocks( read, host.Station.SolidsOf );
				return true;
			} ) ).ToArray() )
				await work;
		}
		prepareTime = clock.ElapsedMilliseconds - readTime;
		await GameTask.MainThread();
		var pause = Stopwatch.StartNew();
		foreach ( var (model, isLoose, breaks) in read.SelectMany( x => x.Models ).Select( x => (x.Model, x.Loose, x.Breaks) ).Distinct() )
		{
			if ( isLoose )
				host.Station.GetLoose( model );
			else if ( breaks )
				host.Station.GetBreakable( model );
			else
				host.Station.Get( model );
			// Not all of it in one frame
			if ( pause.ElapsedMilliseconds > 30 )
			{
				await GameTask.Yield();
				pause.Restart();
			}
		}
		if ( read.Any( x => x.Models.Any( y => y.Breaks ) ) )
			host.Station.GetShards();
		host.Station.Forget();
		modelTime = clock.ElapsedMilliseconds - readTime - prepareTime;
		return await base.LoadAsync();
	}

	StationLevel Read( PreyGameMount host, StationArea area )
	{
		try
		{
			// On its own, an area is moved to the middle of the map, where numbers are the most exact
			return new StationLevel( host, host.GetTemplates(), area, Whole ? area.OnStation * Numerics.Matrix4x4.CreateTranslation( -StationArea.Middle ) : Numerics.Matrix4x4.CreateTranslation( -StationLevel.StartOf( host, area ) ), Whole );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: couldn't read {area.Title}: {e.Message}" );
			return null;
		}
	}

	protected override void BuildScene()
	{
		StationWorld.Building.SetTarget( Game.ActiveScene );
		Game.ActiveScene.NavMesh.DeferGeneration = true;
		levels ??= areas.Select( x => Read( Host, x ) ).Where( x => x is not null ).ToList();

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
