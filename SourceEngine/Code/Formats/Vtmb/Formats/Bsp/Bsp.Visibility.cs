using System;

namespace Source1.Vtmb;

internal partial class BspFile
{
	internal readonly record struct BspNode( int Plane, int Front, int Back, int FirstFace = 0, int FaceCount = 0 );
	internal readonly record struct BspLeaf( int Contents, int Area, int FirstFace, int FaceCount, int Cluster );

	internal BspNode[] Nodes = [];
	internal BspLeaf[] Leaves = [];
	internal ushort[] LeafFaces = [];
	private byte[] _leafData = [];
	private ushort[] _leafBrushes = [];
	private byte[] _brushData = [];
	private byte[] _brushSideData = [];

	/// <summary>
	/// Every contents bit among the brushes of a brush model, walked from its head node. PHYSCOLLIDE text often leaves a solid's
	/// contents out, so this is what can tell a brush that only stops movement from a wall.
	/// </summary>
	internal int ModelBrushContents( int model )
	{
		var contents = 0;
		var pending = new Stack<int>();
		pending.Push( Models[model].HeadNode );
		while ( pending.Count > 0 )
		{
			var child = pending.Pop();
			if ( child >= 0 )
			{
				pending.Push( Nodes[child].Front );
				pending.Push( Nodes[child].Back );
				continue;
			}
			var offset = (-1 - child) * 32;
			var first = BitConverter.ToUInt16( _leafData, offset + 24 );
			var count = BitConverter.ToUInt16( _leafData, offset + 26 );
			for ( var i = first; i < first + count && i < _leafBrushes.Length; i++ )
			{
				var brush = _leafBrushes[i] * 12;
				if ( brush + 12 <= _brushData.Length )
					contents |= BitConverter.ToInt32( _brushData, brush + 8 );
			}
		}
		return contents;
	}
	/// <summary>
	/// The convex brushes of a brush model, each as its side planes (normal, distance) in the model's local space, found by
	/// walking its leaves from the head node. <c>dbrush_t</c> is firstside, numsides, contents; <c>dbrushside_t</c> starts
	/// with its ushort plane number.
	/// </summary>
	internal List<BspPlane[]> ModelBrushes( int model )
	{
		var brushes = new List<BspPlane[]>();
		var seen = new HashSet<int>();
		var pending = new Stack<int>();
		pending.Push( Models[model].HeadNode );
		while ( pending.Count > 0 )
		{
			var child = pending.Pop();
			if ( child >= 0 )
			{
				pending.Push( Nodes[child].Front );
				pending.Push( Nodes[child].Back );
				continue;
			}
			var offset = (-1 - child) * 32;
			var first = BitConverter.ToUInt16( _leafData, offset + 24 );
			var count = BitConverter.ToUInt16( _leafData, offset + 26 );
			for ( var i = first; i < first + count && i < _leafBrushes.Length; i++ )
			{
				var index = _leafBrushes[i];
				var brush = index * 12;
				if ( !seen.Add( index ) || brush + 12 > _brushData.Length )
					continue;
				var firstSide = BitConverter.ToInt32( _brushData, brush );
				var sideCount = BitConverter.ToInt32( _brushData, brush + 4 );
				if ( sideCount <= 0 || (firstSide + sideCount) * 8 > _brushSideData.Length )
					continue;
				var planes = new BspPlane[sideCount];
				for ( var s = 0; s < sideCount; s++ )
					planes[s] = Planes[BitConverter.ToUInt16( _brushSideData, (firstSide + s) * 8 )];
				brushes.Add( planes );
			}
		}
		return brushes;
	}

	/// <summary>
	/// Every brush whose contents carry <paramref name="contents"/>, as world-space side planes. VBSP folds a <c>func_ladder</c>
	/// into the world as brushes with ladder contents and drops the entity, so this is the only place ladders survive.
	/// </summary>
	internal List<BspPlane[]> BrushesWithContents( int contents )
	{
		var brushes = new List<BspPlane[]>();
		for ( var brush = 0; brush + 12 <= _brushData.Length; brush += 12 )
		{
			if ( (BitConverter.ToInt32( _brushData, brush + 8 ) & contents) == 0 )
				continue;
			var firstSide = BitConverter.ToInt32( _brushData, brush );
			var sideCount = BitConverter.ToInt32( _brushData, brush + 4 );
			if ( sideCount <= 0 || (firstSide + sideCount) * 8 > _brushSideData.Length )
				continue;
			var planes = new BspPlane[sideCount];
			for ( var s = 0; s < sideCount; s++ )
				planes[s] = Planes[BitConverter.ToUInt16( _brushSideData, (firstSide + s) * 8 )];
			brushes.Add( planes );
		}
		return brushes;
	}

	private bool[] skyboxFaces = [];

	/// <summary>The 3D skybox camera, when the map has one in its own area.</summary>
	public MapEntity SkyCamera { get; private set; }

	/// <summary>The BSP area the 3D skybox pass draws, or -1.</summary>
	public int SkyboxArea { get; private set; } = -1;

	public bool IsSkyboxFace( int face ) => skyboxFaces.Length > 0 && skyboxFaces[face];

	public bool IsSkyboxPosition( Vector3 position )
	{
		if ( SkyboxArea < 0 || Leaves.Length == 0 )
			return false;
		var leaf = Leaves[FindLeaf( position )];
		return leaf.Area == SkyboxArea;
	}

	public bool IsSkyboxProp( MapProp prop )
	{
		if ( SkyboxArea < 0 )
			return false;
		var checkedLeaf = false;
		foreach ( var index in prop.Leaves ?? [] )
		{
			if ( index >= Leaves.Length || (Leaves[index].Contents & BspContents.Solid) != 0 )
				continue;
			if ( Leaves[index].Area != SkyboxArea )
				return false;
			checkedLeaf = true;
		}
		if ( checkedLeaf )
			return true;

		// No open leaf to go by. A detail prop records the single leaf at its origin, and one sitting on the ground
		// (sm_hub_1's grass and trash) often lands in the solid leaf below: with nothing to contradict it, it counted
		// as a skybox prop and was built a second time inside the skybox, 16 times its size. Ask the open space just
		// above the origin instead.
		return IsSkyboxPosition( prop.Position + Vector3.Up * 8f );
	}

	/// <summary>
	/// <c>dnode_t</c> and the 32-byte <c>dleaf_t</c>: <c>contents</c> @0, <c>cluster</c> @4, area in the low 9 bits of @6,
	/// <c>firstleafface</c>/<c>numleaffaces</c> @20/@22.
	/// </summary>
	internal void ReadSpatialData( Stream stream, long fileStart, (int offset, int length, int version)[] lumps )
	{
		var nodeData = ReadRaw( stream, fileStart, lumps[5] );
		var leafData = ReadRaw( stream, fileStart, lumps[10] );
		_leafData = leafData;
		_leafBrushes = ReadLump<ushort>( stream, fileStart, lumps[17] );
		_brushData = ReadRaw( stream, fileStart, lumps[18] );
		_brushSideData = ReadRaw( stream, fileStart, lumps[19] );
		if ( nodeData.Length % 32 != 0 || leafData.Length % 32 != 0 )
			throw new InvalidDataException( "Invalid BSP node or leaf lump." );
		Nodes = new BspNode[nodeData.Length / 32];
		for ( int i = 0; i < Nodes.Length; i++ )
		{
			int offset = i * 32;
			Nodes[i] = new BspNode( BitConverter.ToInt32( nodeData, offset ), BitConverter.ToInt32( nodeData, offset + 4 ), BitConverter.ToInt32( nodeData, offset + 8 ),
				BitConverter.ToUInt16( nodeData, offset + 24 ), BitConverter.ToUInt16( nodeData, offset + 26 ) );
		}

		LeafFaces = ReadLump<ushort>( stream, fileStart, lumps[16] );
		Leaves = new BspLeaf[leafData.Length / 32];
		for ( int i = 0; i < Leaves.Length; i++ )
		{
			int offset = i * 32;
			var leaf = new BspLeaf( BitConverter.ToInt32( leafData, offset ), BitConverter.ToUInt16( leafData, offset + 6 ) & 0x1ff,
				BitConverter.ToUInt16( leafData, offset + 20 ), BitConverter.ToUInt16( leafData, offset + 22 ), BitConverter.ToInt16( leafData, offset + 4 ) );
			ValidateRange( leaf.FirstFace, leaf.FaceCount, LeafFaces.Length, "Leaf faces" );
			Leaves[i] = leaf;
		}

		foreach ( var face in LeafFaces )
			ValidateRange( face, 1, Faces.Length, "Leaf face index" );
		if ( Nodes.Length == 0 || Leaves.Length == 0 )
			return;
		foreach ( var node in Nodes )
		{
			ValidateRange( node.Plane, 1, Planes.Length, "Node plane" );
			ValidateChild( node.Front );
			ValidateChild( node.Back );
		}
		ValidateChild( Models[0].HeadNode );

		void ValidateChild( int child )
		{
			if ( child >= 0 )
				ValidateRange( child, 1, Nodes.Length, "Node child" );
			else
				ValidateRange( -1L - child, 1, Leaves.Length, "Node leaf" );
		}
	}

	/// <summary>
	/// The 3D skybox pass draws exactly one BSP area: the one holding <c>sky_camera</c>. Faces reached only from
	/// that area belong to the skybox; faces shared with the playable world stay in the world.
	/// </summary>
	internal void ReadSkyboxAreas()
	{
		var camera = Entities.LastOrDefault( entity => entity.ClassName.Equals( "sky_camera", StringComparison.OrdinalIgnoreCase ) );
		if ( camera is null || Leaves.Length == 0 || Nodes.Length == 0 )
			return;
		var cameraLeaf = Leaves[FindLeaf( camera.Vector( "origin" ) )];
		if ( (cameraLeaf.Contents & BspContents.Solid) != 0 || cameraLeaf.Area == 0 )
		{
			Log.Warning( "BSP sky_camera is in solid or has no isolated area; the 3D skybox was not separated." );
			return;
		}

		SkyCamera = camera;
		SkyboxArea = cameraLeaf.Area;
		skyboxFaces = new bool[Faces.Length];
		var worldFaces = new bool[Faces.Length];
		foreach ( var leaf in Leaves )
		{
			if ( (leaf.Contents & BspContents.Solid) != 0 )
				continue;
			var faces = leaf.Area == SkyboxArea ? skyboxFaces : worldFaces;
			for ( int i = leaf.FirstFace; i < leaf.FirstFace + leaf.FaceCount; i++ )
				faces[LeafFaces[i]] = true;
		}

		for ( int i = 0; i < skyboxFaces.Length; i++ )
			skyboxFaces[i] &= !worldFaces[i];
		ClassifySkyboxDisplacements();
	}

	/// <summary>Displacements are not in the leaf face lists, so their bounds are pushed down the tree instead.</summary>
	private void ClassifySkyboxDisplacements()
	{
		var pending = new Stack<int>();
		var world = Models[0];
		for ( int i = world.FirstFace; i < world.FirstFace + world.FaceCount; i++ )
		{
			if ( Faces[i].DispInfo >= 0 )
				skyboxFaces[i] = IsSkyboxOnly( DisplacementBounds( Faces[i] ), pending );
		}
	}

	/// <summary>A displacement's bounds from its displaced vertices, grown by a unit so the leaves it lies on are touched.</summary>
	private BBox DisplacementBounds( BspFace face )
	{
		Span<Vector3> corners = stackalloc Vector3[4];
		var disp = DispInfos[face.DispInfo];
		BspGeometry.GetDisplacementCorners( this, face, corners );
		int size = (1 << disp.Power) + 1;
		BBox? bounds = null;
		for ( int y = 0; y < size; y++ )
			for ( int x = 0; x < size; x++ )
			{
				var offset = DispVerts[disp.DispVertStart + x + y * size];
				var position = BspGeometry.DisplacementBasePosition( corners, x / (float)(size - 1), y / (float)(size - 1) ) + offset.Vector * offset.Dist;
				bounds = bounds?.AddPoint( position ) ?? new BBox( position, position );
			}

		return new BBox( bounds.Value.Mins - Vector3.One, bounds.Value.Maxs + Vector3.One );
	}

	private bool IsSkyboxOnly( BBox bounds, Stack<int> pending )
	{
		bool skybox = false;
		pending.Clear();
		pending.Push( Models[0].HeadNode );
		while ( pending.TryPop( out int index ) )
		{
			if ( index < 0 )
			{
				var leaf = Leaves[-1 - index];
				if ( (leaf.Contents & BspContents.Solid) != 0 )
					continue;
				if ( leaf.Area != SkyboxArea )
					return false;
				skybox = true;
				continue;
			}

			var node = Nodes[index];
			var plane = Planes[node.Plane];
			var leading = new Vector3( plane.Normal.x < 0 ? bounds.Mins.x : bounds.Maxs.x, plane.Normal.y < 0 ? bounds.Mins.y : bounds.Maxs.y, plane.Normal.z < 0 ? bounds.Mins.z : bounds.Maxs.z );
			var trailing = new Vector3( plane.Normal.x < 0 ? bounds.Maxs.x : bounds.Mins.x, plane.Normal.y < 0 ? bounds.Maxs.y : bounds.Mins.y, plane.Normal.z < 0 ? bounds.Maxs.z : bounds.Mins.z );
			if ( Vector3.Dot( leading, plane.Normal ) >= plane.Dist )
				pending.Push( node.Front );
			if ( Vector3.Dot( trailing, plane.Normal ) < plane.Dist )
				pending.Push( node.Back );
		}

		return skybox;
	}

	internal int FindLeaf( Vector3 position )
	{
		int index = Models[0].HeadNode;
		var guard = 0;
		while ( index >= 0 )
		{
			if ( ++guard > Nodes.Length )
				throw new InvalidDataException( "BSP node tree contains a cycle." );
			var node = Nodes[index];
			var plane = Planes[node.Plane];
			index = Vector3.Dot( position, plane.Normal ) - plane.Dist < 0 ? node.Back : node.Front;
		}

		return -1 - index;
	}
}
