using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>Hands streamed level definitions to the component, which only keeps an ID across the scene handoff.</summary>
static class LevelStreamStore
{
	static readonly Dictionary<int, (WorldLoader Loader, List<UeStreamedLevel> Levels)> Entries = [];
	static int _nextId;

	public static int Add( WorldLoader loader, List<UeStreamedLevel> levels )
	{
		Entries[++_nextId] = (loader, levels);
		return _nextId;
	}

	public static bool TryGet( int id, out (WorldLoader Loader, List<UeStreamedLevel> Levels) entry ) => Entries.TryGetValue( id, out entry );

	public static void Remove( int id ) => Entries.Remove( id );
}

/// <summary>
/// Builds enclosed sublevels when the camera enters their Unreal streaming volumes and removes them after it leaves.
/// </summary>
public sealed class TowerUniteLevelStreamer : Component
{
	const double FrameBudgetMs = 12;
	// Rebuilding an interior is far more expensive than keeping it, so stepping out briefly must not drop it.
	const float UnloadDelay = 60f;

	sealed class Level
	{
		public required UeStreamedLevel Definition;
		public required BBox[] Volumes;
		public GameObject? Root;
		public WorldLoader.LevelResources? Resources;
		public bool Ready;
		public bool Failed;
		public float LastInside;
	}

	[Property] public int StreamId { get; set; }

	readonly List<Level> _levels = [];
	WorldLoader? _loader;
	Level? _building;
	Task<UeWorldScene>? _reading;
	IEnumerator<int>? _steps;

	// OnStart can run before the scene handoff restores StreamId, so resolve it on the first update instead.
	void Initialize()
	{
		if ( !LevelStreamStore.TryGet( StreamId, out var entry ) ) return;
		_loader = entry.Loader;
		foreach ( var level in entry.Levels )
			_levels.Add( new Level { Definition = level, Volumes = level.Volumes.Select( Bounds ).OrderByDescending( b => b.Volume ).ToArray() } );
	}

	static BBox Bounds( UeVector3[] points )
	{
		var first = Ue4Convert.Point( points[0] );
		var bounds = new BBox { Mins = first, Maxs = first };
		foreach ( var point in points ) bounds = bounds.AddPoint( Ue4Convert.Point( point ) );
		return bounds;
	}

	protected override void OnUpdate()
	{
		if ( _loader == null ) Initialize();
		if ( _loader == null || Scene.Camera is not { } camera || !camera.IsValid() ) return;
		var position = camera.WorldPosition;
		foreach ( var level in _levels )
		{
			if ( level.Volumes.Any( v => v.Contains( position ) ) )
			{
				level.LastInside = Time.Now;
				if ( _building == null && !level.Ready && !level.Failed ) Begin( level );
			}
			else if ( level.Ready && Time.Now - level.LastInside > UnloadDelay ) Unload( level );
		}
		if ( _building != null ) Advance( _building );
	}

	void Begin( Level level )
	{
		_building = level;
		var loader = _loader!;
		_reading = GameTask.RunInThreadAsync( () => loader.ReadStreamedLevel( level.Definition ) );
	}

	void Advance( Level level )
	{
		if ( !_reading!.IsCompleted ) return;
		try
		{
			if ( _steps == null )
			{
				var package = level.Definition.Package;
				level.Root = new GameObject( GameObject, true, package[( package.LastIndexOf( '/' ) + 1 )..] ) { NetworkMode = NetworkMode.Never };
				_steps = _loader!.BuildStreamedLevel( _reading.Result, level.Root, level.Volumes[0], resources => level.Resources = resources ).GetEnumerator();
			}
			var timer = Stopwatch.StartNew();
			while ( timer.Elapsed.TotalMilliseconds < FrameBudgetMs )
			{
				if ( _steps.MoveNext() ) continue;
				level.Ready = true;
				break;
			}
			if ( !level.Ready ) return;
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Could not stream {level.Definition.Package}" );
			level.Failed = true;
			Unload( level );
		}
		_steps?.Dispose();
		_steps = null;
		_reading = null;
		_building = null;
	}

	void Unload( Level level )
	{
		level.Ready = false;
		level.Root?.Destroy();
		level.Root = null;
		if ( level.Resources != null ) _loader!.ReleaseLevel( level.Resources );
		level.Resources = null;
	}
}
