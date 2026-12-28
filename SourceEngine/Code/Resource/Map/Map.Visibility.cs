using System;
using static Source1.SourceVisibility;

namespace Source1;

partial class MapLoader
{
	sealed class VisibilityBuilder( BspFile bsp )
	{
		readonly List<Renderer> renderers = [];
		readonly List<Batch> batches = [];
		readonly List<Leaf> coverage = [];
		readonly HashSet<Leaf> unique = [];
		readonly Stack<int> pending = [];
		readonly List<int> indices = [];

		// A material may occur on both sides of a portal. Keep shared faces in a
		// separate batch so either side can make them visible.
		public IEnumerable<IGrouping<int, int>> WorldFaces()
		{
			var areas = new int[bsp.Faces.Length];
			foreach ( var leaf in bsp.leaves )
			{
				if ( leaf.Cluster < 0 || leaf.Area <= 0 ) continue;
				for ( int i = 0; i < leaf.FaceCount; i++ )
				{
					ref int area = ref areas[bsp.leafFaces[leaf.FirstFace + i]];
					area = area == 0 || area == leaf.Area ? leaf.Area : -1;
				}
			}

			// Displacements have no leaf-face links. Use their deformed bounds.
			var world = bsp.Models[0];
			for ( int i = world.FirstFace; i < world.FirstFace + world.FaceCount; i++ )
			{
				int disp = bsp.Faces[i].DispInfo;
				if ( disp >= 0 ) areas[i] = bsp.displacementAreas[disp];
			}
			return Enumerable.Range( world.FirstFace, world.FaceCount )
				.GroupBy( face => Math.Max( 0, areas[face] ) );
		}

		public void AddProp( ModelRenderer renderer, ushort[] leaves )
		{
			foreach ( int index in leaves )
				Include( index, 0 );
			Record( renderer, renderer.Model.Bounds.Transform( renderer.WorldTransform ) );
		}

		public void Add( Renderer renderer, BBox bounds, int area = 0 )
		{
			indices.Clear();
			if ( renderer is AggregateRenderer aggregate )
			{
				foreach ( var fragment in aggregate.Fragments )
					bsp.ReachedLeaves( fragment.Bounds.Grow( 1 ), pending, indices );
			}
			else
			{
				bsp.ReachedLeaves( bounds.Grow( 1 ), pending, indices );
			}

			foreach ( var index in indices )
				Include( index, area );
			Record( renderer, bounds );
		}

		void Include( int index, int area )
		{
			var leaf = bsp.leaves[index];
			if ( leaf.Cluster >= 0 && leaf.Cluster < bsp.ClusterCount && (area == 0 || leaf.Area == area) )
				unique.Add( new Leaf( leaf.Cluster, leaf.Area ) );
		}

		void Record( Renderer renderer, BBox bounds )
		{
			if ( unique.Count == 0 ) return;
			renderers.Add( renderer );
			batches.Add( new Batch( coverage.Count, unique.Count, bounds ) );
			coverage.AddRange( unique );
			unique.Clear();
		}

		public void Build( GameObject world )
		{
			if ( renderers.Count == 0 ) return;
			var component = world.AddComponent<SourceVisibility>( false );
			component.Targets = renderers.ToArray();
			component.Data = new VisibilityData
			{
				Root = bsp.Models[0].HeadNode,
				Nodes = bsp.nodes.Select( node =>
				{
					var plane = bsp.Planes[node.Plane];
					return new Node( plane.Normal, plane.Dist, node.Front, node.Back );
				} ).ToArray(),
				Leaves = bsp.leaves.Select( leaf => new Leaf( leaf.Cluster, leaf.Area ) ).ToArray(),
				Pvs = bsp.visibility,
				Areas = bsp.areas,
				Portals = bsp.portals.Select( portal =>
				{
					var plane = bsp.Planes[portal.Plane];
					return new SourceVisibility.Portal( plane.Normal, plane.Dist, portal.Other, portal.First, portal.Count );
				} ).ToArray(),
				Vertices = bsp.portalVertices,
				Batches = batches.ToArray(),
				Coverage = coverage.ToArray()
			};
			component.Enabled = true;
		}
	}
}
