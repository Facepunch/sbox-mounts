using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class JunkLevel : FootScene
{
	protected override Texture GetThumbnail() => Host.MissionArt( 10 );

	public override string Title => "4b. Junk Heap – IG-88";
	readonly List<Resource> resources = new();
	internal LevelData.Hunter Hunter;

	protected override void ReleaseLevel()
	{
		Hunter = null;
		resources.Clear();
	}

	protected override void BuildLevel()
	{
		using var data = Host.OpenData( "DATA10.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		const string name = "sote/junk";
		var meshes = new PcMeshes( level, new PcPictures( exe ), name, staged );
		var hunter = level.ReadHunter( meshes );
		var world = BuildWorld( 10, level, level.ReadRegions(), meshes, staged, name );
		world.NetworkMode = NetworkMode.Never;
		FootWorld.Spawn( level.PlayerStart(), world, "Junk Heap start" );
		var boss = new GameObject( true, "IG-88" ) { Parent = world };
		boss.Tags.Add( "npc" );
		boss.WorldPosition = hunter.Start * PcMeshes.Scale;
		boss.AddComponent<JunkHunter>();
		Hunter = hunter;
		resources.AddRange( staged );
	}
}

// PC 43F970, 457560, 43F760. Search scratch belongs to one boss.
// Ties are settled by the first node in the DATA10 table.
internal sealed class JunkPath( LevelData.Waypoint[] graph )
{
	readonly int[] previous = new int[graph.Length];
	readonly float[] distance = new float[graph.Length];
	readonly bool[] visited = new bool[graph.Length];
	readonly int[] nearest = new int[8];
	readonly float[] ranges = new float[8];

	internal int Closest( Vector3 point, Scene scene = null, GameObject ignore = null )
	{
		Array.Fill( ranges, 100000f );
		for ( int i = 0; i < graph.Length; ++i )
		{
			float d = (graph[i].Position - point).Length;
			if ( d >= ranges[7] ) continue;
			int k = 7;
			while ( k > 0 && ranges[k-1] > d )
			{
				ranges[k] = ranges[k-1];
				nearest[k] = nearest[k-1];
				k--;
			}
			ranges[k] = d;
			nearest[k] = i;
		}
		if ( scene != null )
		{
			foreach ( int index in nearest )
			{
				var ray = scene.Trace.Ray( point * PcMeshes.Scale, graph[index].Position * PcMeshes.Scale );
				if ( !ray.IgnoreGameObjectHierarchy( ignore ).Run().Hit ) return index;
			}
		}
		return nearest[0];
	}

	internal int Next( int from, int to )
	{
		if ( from == to ) return from;
		Array.Fill( distance, 100000f );
		Array.Clear( visited );
		distance[from] = 0;
		for ( int current = from; current != to; )
		{
			visited[current] = true;
			foreach ( var link in graph[current].Links )
			{
				int candidate = link.Target;
				if ( visited[candidate] ) continue;
				float cost = distance[current] + (graph[candidate].Position - graph[current].Position).Length;
				if ( cost >= distance[candidate] ) continue;
				distance[candidate] = cost;
				previous[candidate] = current;
			}
			int best = -1;
			for ( int i = 0; i < graph.Length; ++i )
				if ( !visited[i] && distance[i] < (best < 0 ? 100000f : distance[best]) ) best = i;
			if ( best < 0 ) return from;
			current = best;
		}
		while ( previous[to] != from ) to = previous[to];
		return to;
	}
}
