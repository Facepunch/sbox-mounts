using System;

namespace Source1;

/// <summary>Additional viewpoints whose potential visibility must be included in the current scene.</summary>
internal interface IVisibilitySource
{
	void AddVisibilityOrigins( List<Vector3> origins );
}

[Hide]
public sealed class SourceVisibility : Component, Component.DontExecuteOnServer
{
	internal readonly record struct Node( Vector3 Normal, float Distance, int Front, int Back );
	internal readonly record struct Leaf( int Cluster, int Area );
	internal readonly record struct Portal( Vector3 Normal, float Distance, int Other, int First, int Count );
	internal readonly record struct Batch( int First, int Count, BBox Bounds );

	public sealed class VisibilityData : BlobData
	{
		internal int Root;
		internal Node[] Nodes = [];
		internal Leaf[] Leaves = [];
		internal byte[] Pvs = [];
		internal BspFile.Area[] Areas = [];
		internal Portal[] Portals = [];
		internal Vector3[] Vertices = [];
		internal Batch[] Batches = [];
		internal Leaf[] Coverage = [];

		public override void Serialize( ref Writer writer )
		{
			writer.Stream.Write( Root );
			writer.Stream.WriteArray( Nodes );
			writer.Stream.WriteArray( Leaves );
			writer.Stream.WriteArray( Pvs );
			writer.Stream.WriteArray( Areas );
			writer.Stream.WriteArray( Portals );
			writer.Stream.WriteArray( Vertices );
			writer.Stream.WriteArray( Batches );
			writer.Stream.WriteArray( Coverage );
		}

		public override void Deserialize( ref Reader reader )
		{
			Root = reader.Stream.Read<int>();
			Nodes = reader.Stream.ReadArray<Node>();
			Leaves = reader.Stream.ReadArray<Leaf>();
			Pvs = reader.Stream.ReadArray<byte>();
			Areas = reader.Stream.ReadArray<BspFile.Area>();
			Portals = reader.Stream.ReadArray<Portal>();
			Vertices = reader.Stream.ReadArray<Vector3>();
			Batches = reader.Stream.ReadArray<Batch>();
			Coverage = reader.Stream.ReadArray<Leaf>();
		}

		internal Leaf FindLeaf( Vector3 point ) => Leaves[FindLeafIndex( point )];

		internal int FindLeafIndex( Vector3 point )
		{
			int index = Root;
			while ( index >= 0 )
			{
				ref readonly var node = ref Nodes[index];
				index = Vector3.Dot( point, node.Normal ) < node.Distance ? node.Back : node.Front;
			}
			return -1 - index;
		}
	}

	[Property, Hide] public VisibilityData Data { get; set; } = new();
	[Property, Hide] public Renderer[] Targets { get; set; } = [];

	readonly Stack<int> pending = [];
	readonly List<(int Target, int First, int End)> throughPortals = [];
	readonly List<int> visibleAreas = [];
	Transform lastEye;
	Vector2 lastExtent;
	Rect[] windows;
	byte[] pvs;
	readonly List<Vector3> origins = [];
	byte[] extraPvs;
	readonly List<int> extraClusters = [];
	readonly List<int> sampledClusters = [];
	Leaf previous = new( -1, -1 );

	protected override void OnDisabled() => ResetVisibility();

	void ResetVisibility()
	{
		if ( previous.Cluster < 0 ) return;
		previous = new( -1, -1 );
		foreach ( var target in Targets )
			if ( target.IsValid() && !target.RenderOptions.Game ) target.RenderOptions.Game = true;
	}

	protected override void OnPreRender()
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() || camera.Orthographic || camera.CustomProjectionMatrix is not null || Data.Pvs.Length < 4 || Targets.Length != Data.Batches.Length )
		{
			ResetVisibility();
			return;
		}

		var eye = WorldTransform.ToLocal( camera.View.Transform );
		var current = Data.FindLeaf( eye.Position );
		int clusters = BitConverter.ToInt32( Data.Pvs );
		if ( current.Cluster < 0 || current.Cluster >= clusters )
		{
			ResetVisibility();
			return;
		}

		origins.Clear();
		foreach ( var source in Scene.GetAllComponents<IVisibilitySource>() )
			source.AddVisibilityOrigins( origins );

		sampledClusters.Clear();
		foreach ( var point in origins )
		{
			var cluster = Data.FindLeaf( WorldTransform.PointToLocal( point ) ).Cluster;
			if ( cluster >= 0 && cluster < clusters && !sampledClusters.Contains( cluster ) )
				sampledClusters.Add( cluster );
		}

		bool changed = previous != current || !sampledClusters.SequenceEqual( extraClusters );
		if ( changed )
		{
			pvs ??= new byte[(clusters + 7) / 8];
			windows ??= new Rect[Data.Areas.Length];
			extraClusters.Clear();
			extraClusters.AddRange( sampledClusters );
			if ( extraClusters.Count > 0 )
			{
				extraPvs ??= new byte[pvs.Length];
				Array.Clear( extraPvs );
				foreach ( var cluster in extraClusters )
				{
					if ( !BspFile.TryDecodePvs( Data.Pvs, cluster, pvs ) )
					{
						ResetVisibility();
						return;
					}
					for ( int i = 0; i < pvs.Length; i++ ) extraPvs[i] |= pvs[i];
				}
			}
			if ( !BspFile.TryDecodePvs( Data.Pvs, current.Cluster, pvs ) )
			{
				ResetVisibility();
				return;
			}
			previous = current;
			CollectVisible( current.Area );
		}

		if ( throughPortals.Count == 0 ) return;
		var size = camera.ScreenRect.Size;
		float aspect = size.x > 0 && size.y > 0 ? size.x / size.y : 1;
		float slope = MathF.Tan( camera.View.FieldOfView.DegreeToRadian() * 0.5f );
		var extent = camera.FovAxis == CameraComponent.Axis.Horizontal ? new Vector2( slope, slope / aspect ) : new Vector2( slope * aspect, slope );
		if ( !changed && eye == lastEye && extent == lastExtent ) return;
		lastEye = eye;
		lastExtent = extent;

		var view = eye.WithScale( 1 ).ToLocal( global::Transform.Zero );
		Flow( current.Area, eye.Position, view, Rect.FromPoints( -extent, extent ) );
		foreach ( var (target, first, end) in throughPortals )
		{
			bool visible = false;
			for ( int i = first; i < end; i++ )
			{
				var window = windows[visibleAreas[i]];
				if ( window.Width <= 0 || !Overlaps( window, Data.Batches[target].Bounds.Transform( view ) ) ) continue;
				visible = true;
				break;
			}
			SetVisible( target, visible );
		}
	}

	static bool InPvs( Leaf leaf, byte[] mask ) => (mask[leaf.Cluster >> 3] & (1 << (leaf.Cluster & 7))) != 0;

	void SetVisible( int index, bool visible )
	{
		var target = Targets[index];
		if ( target.IsValid() && target.RenderOptions.Game != visible )
			target.RenderOptions.Game = visible;
	}

	// Only batches in another potentially visible area depend on the viewing angle.
	void CollectVisible( int area )
	{
		throughPortals.Clear();
		visibleAreas.Clear();
		bool usePortals = area > 0 && area < windows.Length && Data.Portals.Length > 0;
		for ( int i = 0; i < Data.Batches.Length; i++ )
		{
			ref readonly var batch = ref Data.Batches[i];
			bool visible = false;
			int first = visibleAreas.Count;
			foreach ( var leaf in Data.Coverage.AsSpan( batch.First, batch.Count ) )
			{
				// Area windows below are projected from the main eye only.
				// Other views apply their own frustum culling on the GPU.
				if ( extraClusters.Count > 0 && InPvs( leaf, extraPvs ) )
				{
					visible = true;
					break;
				}
				if ( !InPvs( leaf, pvs ) ) continue;
				if ( !usePortals || leaf.Area == area || leaf.Area <= 0 || leaf.Area >= windows.Length )
				{
					visible = true;
					break;
				}
				if ( visibleAreas.Count == first || visibleAreas[^1] != leaf.Area ) visibleAreas.Add( leaf.Area );
			}
			if ( !visible && visibleAreas.Count > first ) throughPortals.Add( (i, first, visibleAreas.Count) );
			else SetVisible( i, visible );
		}
	}

	static bool Overlaps( Rect window, BBox box )
	{
		if ( box.Mins.x <= 0 ) return box.Maxs.x >= 0;
		float near = box.Mins.x, far = box.Maxs.x;
		return box.Maxs.y >= window.Left * (window.Left < 0 ? far : near)
			&& box.Mins.y <= window.Right * (window.Right < 0 ? near : far)
			&& box.Maxs.z >= window.Top * (window.Top < 0 ? far : near)
			&& box.Mins.z <= window.Bottom * (window.Bottom < 0 ? near : far);
	}

	// Each successive opening can only narrow the window. Revisit an area only
	// when another route expands the portion of it visible from the camera.
	void Flow( int start, Vector3 eye, Transform view, Rect screen )
	{
		Array.Clear( windows );
		windows[start] = screen;
		pending.Push( start );
		while ( pending.TryPop( out int index ) )
		{
			var area = Data.Areas[index];
			foreach ( var portal in Data.Portals.AsSpan( area.First, area.Count ) )
			{
				float distance = Vector3.Dot( portal.Normal, eye ) - portal.Distance;
				if ( distance < -0.1f ) continue;
				var window = windows[index];
				if ( distance > 0.1f && portal.Count > 0 )
				{
					window = Rect.Intersect( window, Project( portal, view ) );
					if ( window.Width <= 0 || window.Height <= 0 ) continue;
				}

				ref var other = ref windows[portal.Other];
				if ( other.Width > 0 ) window.Add( other );
				if ( window == other ) continue;
				other = window;
				pending.Push( portal.Other );
			}
		}
	}

	Rect Project( Portal portal, Transform view )
	{
		const float near = 0.001f;
		var vertices = Data.Vertices.AsSpan( portal.First, portal.Count );
		var last = view.PointToWorld( vertices[^1] );
		var rect = default( Rect );
		bool first = true;
		foreach ( var vertex in vertices )
		{
			var point = view.PointToWorld( vertex );
			if ( (point.x >= near) != (last.x >= near) )
				Add( last + (point - last) * ((near - last.x) / (point.x - last.x)) );
			if ( point.x >= near ) Add( point );
			last = point;
		}
		return rect;

		void Add( Vector3 point )
		{
			var uv = new Vector2( point.y, point.z ) / MathF.Max( near, point.x );
			if ( first ) rect = Rect.FromPoints( uv, uv );
			else rect.Add( uv );
			first = false;
		}
	}
}
