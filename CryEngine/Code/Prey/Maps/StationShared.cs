using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey.Maps;

/// <summary>
/// Everybody has the station for themselves, and what somebody does to it is told to all of them. Each remembers that, for an area that's made
/// anew as the station goes elsewhere, and the host tells whoever joins later. Places are as they'd be on a station that has never been moved.
/// </summary>
internal static class StationMemory
{
	static readonly Dictionary<(int, int, int, bool), (Vector3 At, bool Gloo, bool Wide)> changes = new();
	static WeakReference<Scene> of;

	/// <summary>Which area everybody else has said that they're in.</summary>
	static readonly Dictionary<Guid, ulong> places = new();

	/// <summary>Whether the host has been asked for what was before.</summary>
	public static bool Asked;

	static void Know( Scene scene )
	{
		if ( of is not null && of.TryGetTarget( out var known ) && known == scene )
			return;
		Forget();
		places.Clear();
		of = new( scene );
	}

	public static void Forget()
	{
		changes.Clear();
		StationShare.Forget();
		Asked = false;
	}

	/// <summary>Gloo is gone from somewhere, or a door there has been left open or shut.</summary>
	public static void Note( Scene scene, Vector3 at, bool gloo, bool wide )
	{
		Know( scene );
		changes[((int)MathF.Round( at.x ), (int)MathF.Round( at.y ), (int)MathF.Round( at.z ), gloo)] = (at, gloo, wide);
	}

	public static (Vector3 At, bool Gloo, bool Wide)[] For( Scene scene )
	{
		Know( scene );
		return changes.Values.ToArray();
	}

	public static void IsIn( Scene scene, Guid who, ulong area )
	{
		Know( scene );
		places[who] = area;
	}

	public static ulong WhereIs( Scene scene, Guid who )
	{
		Know( scene );
		return places.GetValueOrDefault( who );
	}
}
