using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Numerics = System.Numerics;

namespace Prey.Maps;

/// <summary>Gets areas ready for use: what's in them, their models and textures. The maps do so while there's a loading screen, and a station that's been spawned in the background.</summary>
internal static class StationLoader
{
	/// <summary>Any thread. Null for one that can't be read.</summary>
	public static StationLevel Read( PreyGameMount host, StationArea area, bool whole )
	{
		try
		{
			// On its own, an area is moved to the middle of the map, where numbers are the most exact
			return new StationLevel( host, host.GetTemplates(), area, whole ? area.OnStation * Numerics.Matrix4x4.CreateTranslation( -StationArea.Middle ) : Numerics.Matrix4x4.CreateTranslation( -StationLevel.StartOf( host, area ) ), whole );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: couldn't read {area.Title}: {e.Message}" );
			return null;
		}
	}

	/// <summary>Reads everything's textures and models, with so many threads at once.</summary>
	/// <param name="told">Is told how much of it is done, from 0 to 1.</param>
	/// <param name="stop">Whether nobody wants it any more.</param>
	public static async Task Prepare( PreyGameMount host, IReadOnlyCollection<StationLevel> read, int threads, IEnumerable<Action> more = null, Action<float> told = null, Func<bool> stop = null )
	{
		var needed = read.SelectMany( x => x.Models.Select( y => (y.Model, x.Own) ) ).GroupBy( x => x.Model ).Select( x => x.First() ).ToArray();
		var jobs = needed.Select( x => (Action)(() => host.Station.Prepare( x.Model, x.Own )) )
			.Concat( (read.Any( x => x.Models.Any( y => y.Breaks ) ) ? StationModels.Shards : Array.Empty<ModelKey>()).Select( x => (Action)(() => host.Station.Prepare( x, null )) ) )
			.Concat( read.SelectMany( x => x.Doors ).Where( x => x.Opens is not null || x.Closes is not null ).DistinctBy( x => (x.Model, x.Opens) ).Select( x => (Action)(() => host.Station.PrepareDoor( x.Model, x.Opens, x.Closes )) ) )
			.Concat( read.SelectMany( x => x.Decals ).Select( x => x.Material ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (Action)(() => host.Station.Materials.Prepare( x, 0 )) ) )
			.Concat( read.SelectMany( x => x.Probes ).Select( x => x.Texture ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (Action)(() => host.Probes.Prepare( x, StationWorld.ProbeSize )) ) )
			.Concat( more ?? Array.Empty<Action>() )
			.ToArray();
		int next = -1;
		var workers = Enumerable.Range( 0, threads ).Select( _ => GameTask.RunInThreadAsync( () =>
		{
			for ( int i; (i = System.Threading.Interlocked.Increment( ref next )) < jobs.Length && stop?.Invoke() != true; )
			{
				jobs[i]();
				told?.Invoke( (float)i / jobs.Length );
			}
			return true;
		} ) ).ToArray();
		foreach ( var worker in workers )
			await worker;
	}

	/// <summary>Which walls of each are in the way in another, once all of them have been prepared.</summary>
	public static async Task FindBlocks( PreyGameMount host, IReadOnlyCollection<StationLevel> read )
	{
		if ( !read.Any( x => x.Area.Id == StationArea.Exterior ) )
			return;
		foreach ( var work in read.Select( level => GameTask.RunInThreadAsync( () =>
		{
			level.FindBlocks( read, host.Station.SolidsOf );
			return true;
		} ) ).ToArray() )
			await work;
	}

	/// <summary>Makes models of what's been prepared, which only the main thread can. Not all of it in one frame, but for so many milliseconds of each.</summary>
	public static async Task Make( PreyGameMount host, IReadOnlyCollection<StationLevel> read, double share, Action<float> told = null, Func<bool> stop = null, bool inFrames = false )
	{
		await GameTask.MainThread();
		var pause = Stopwatch.StartNew();
		var all = read.SelectMany( x => x.Models ).Select( x => (x.Model, x.Loose, x.Breaks) ).Distinct().ToArray();
		for ( int i = 0; i < all.Length && stop?.Invoke() != true; i++ )
		{
			var (model, isLoose, breaks) = all[i];
			if ( isLoose )
				host.Station.GetLoose( model );
			else if ( breaks )
				host.Station.GetBreakable( model );
			else
				host.Station.Get( model );
			if ( pause.Elapsed.TotalMilliseconds > share )
			{
				told?.Invoke( (float)i / all.Length );
				// A yield comes back within the same frame, which is fine for as long as there's a loading screen
				if ( inFrames )
					await GameTask.DelayRealtime( 1 );
				else
					await GameTask.Yield();
				pause.Restart();
			}
		}
		if ( read.Any( x => x.Models.Any( y => y.Breaks ) ) )
			host.Station.GetShards();
	}
}
