using System;
using System.Runtime.InteropServices;
using static Source1.BspGeometry;

namespace Source1;

internal partial class BspFile
{
	internal readonly HashSet<int> skyboxAreas = [];
	internal BspNode[] nodes = [];
	internal BspLeaf[] leaves = [];
	internal int[] displacementAreas;
	internal bool[] skyboxFaces = [];
	internal bool[] activeSkyboxFaces = [];
	internal ushort[] leafFaces = [];
	internal int activeSkyboxArea = -1;
	internal byte[] skyboxPvs;
	public MapEntity SkyCamera { get; private set; }

	internal readonly record struct BspNode( int Plane, int Front, int Back, int FirstFace, int FaceCount );
	internal readonly record struct BspLeaf( int Contents, int Area, int FirstFace, int FaceCount, int Cluster, int Flags, int FirstBrush, int BrushCount, BBox Bounds );
	public bool IsSkyboxFace( int face ) => skyboxFaces.Length > 0 && skyboxFaces[face];
	public bool IsActiveSkyboxFace( int face ) => activeSkyboxFaces.Length > 0 && activeSkyboxFaces[face];
	public bool IsSkyboxPosition( Vector3 position ) => skyboxAreas.Count > 0 && skyboxAreas.Contains( leaves[FindLeaf( position )].Area );
	public bool IsActiveSkyboxPosition( Vector3 position ) => activeSkyboxArea >= 0 && IsActiveSkyboxLeaf( leaves[FindLeaf( position )] );

	// A brush entity often has no origin, so the placed bounds of its model say where it is.
	public bool IsSkyboxEntity( MapEntity entity, Func<MapEntity, Angles> angles ) => ModelBounds( entity, angles ) is { } bounds
		? skyboxAreas.Count > 0 && IsSkyboxBounds( bounds, new Stack<int>(), out _ )
		: IsSkyboxPosition( entity.Vector( "origin" ) );
	public bool IsActiveSkyboxEntity( MapEntity entity, Func<MapEntity, Angles> angles ) => ModelBounds( entity, angles ) is { } bounds
		? activeSkyboxArea >= 0 && ReachedLeaves( bounds, new Stack<int>() ).ActiveSkybox
		: IsActiveSkyboxPosition( entity.Vector( "origin" ) );

	BBox? ModelBounds( MapEntity entity, Func<MapEntity, Angles> angles )
	{
		if ( ModelIndex( entity ) is not int index )
			return null;
		var bounds = new BBox( Models[index].Mins, Models[index].Maxs ).Transform( new Transform( entity.Vector( "origin" ), Rotation.From( angles( entity ) ) ) );
		return new BBox( bounds.Mins - Vector3.One, bounds.Maxs + Vector3.One );
	}

	int? ModelIndex( MapEntity entity ) =>
		entity.Get( "model" ) is { } path && path.StartsWith( '*' ) && int.TryParse( path.AsSpan( 1 ), out int index ) && index > 0 && index < Models.Length ? index : null;

	public bool IsSkyboxProp( MapProp prop, bool active )
	{
		if ( prop.Leaves is not { Length: > 0 } || (active ? activeSkyboxArea < 0 : skyboxAreas.Count == 0) )
			return active ? IsActiveSkyboxPosition( prop.Position ) : !IsSkyboxPosition( prop.Position );
		foreach ( var index in prop.Leaves )
		{
			ValidateRange( index, 1, leaves.Length, "Static-prop leaf index" );
			var leaf = leaves[index];
			if ( active ? IsActiveSkyboxLeaf( leaf ) : (leaf.Contents & 1) == 0 && !skyboxAreas.Contains( leaf.Area ) )
				return true;
		}

		return false;
	}

	internal bool IsActiveSkyboxLeaf( BspLeaf leaf ) => leaf.Area == activeSkyboxArea && (leaf.Contents & 1) == 0 && (skyboxPvs is null || leaf.Cluster >= 0 && leaf.Cluster / 8 < skyboxPvs.Length && (skyboxPvs[leaf.Cluster / 8] & (1 << (leaf.Cluster & 7))) != 0);
	internal void ReadSkyboxAreas( Stream stream, long fileStart, (int offset, int length, int version, int uncompressedSize)[] lumps, IReadOnlySet<string> playerStarts )
	{
		var camera = Entities.LastOrDefault( entity => string.Equals( entity.Get( "classname" ), "sky_camera", StringComparison.OrdinalIgnoreCase ) );
		if ( camera is null )
			return;
		ReadSpatialData( stream, fileStart, lumps );
		var cameraLeaf = leaves[FindLeaf( camera.Vector( "origin" ) )];
		if ( (cameraLeaf.Contents & 1) != 0 )
			throw new InvalidDataException( "BSP sky_camera is inside solid geometry." );
		if ( cameraLeaf.Area == 255 )
			return;
		SkyCamera = camera;
		activeSkyboxArea = cameraLeaf.Area;
		if ( cameraLeaf.Area == 0 )
		{
			Log.Trace( "BSP sky_camera has no isolated area; shared geometry is retained in both views." );
		}
		else
		{
			skyboxAreas.Add( cameraLeaf.Area );
			if ( cameraLeaf.Area >= areas.Length || areas[cameraLeaf.Area].Count > 0 || HoldsPlayers( cameraLeaf.Area, playerStarts ) )
			{
				skyboxAreas.Clear();
				Log.Trace( "BSP sky_camera area has an areaportal, a player start or a teleport destination; it is retained in both views." );
			}
		}

		skyboxPvs = ReadPvs( cameraLeaf.Cluster );
		skyboxFaces = new bool[Faces.Length];
		activeSkyboxFaces = new bool[Faces.Length];
		var mainFaces = new bool[Faces.Length];
		foreach ( var leaf in leaves )
		{
			if ( (leaf.Contents & 1) != 0 )
				continue;
			var faces = skyboxAreas.Contains( leaf.Area ) ? skyboxFaces : mainFaces;
			for ( int i = leaf.FirstFace; i < leaf.FirstFace + leaf.FaceCount; i++ )
			{
				faces[leafFaces[i]] = true;
				if ( IsActiveSkyboxLeaf( leaf ) )
					activeSkyboxFaces[leafFaces[i]] = true;
			}
		}

		for ( int i = 0; i < skyboxFaces.Length; i++ )
			skyboxFaces[i] &= !mainFaces[i];
	}

	// Players stand where they spawn or where a teleport puts them. The camera's area is in skyboxAreas while this runs.
	bool HoldsPlayers( int area, IReadOnlySet<string> playerStarts )
	{
		var targets = Entities.Where( entity => string.Equals( entity.Get( "classname" ), "trigger_teleport", StringComparison.OrdinalIgnoreCase ) )
			.Select( entity => entity.Get( "target" ) ).Where( target => !string.IsNullOrEmpty( target ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		var pending = new Stack<int>();
		foreach ( var entity in Entities )
		{
			var className = entity.Get( "classname" )?.ToLowerInvariant();
			// With a landmark the actor keeps its offset from it, so it lands anywhere in the trigger moved by destination - landmark.
			if ( className == "trigger_teleport" && ModelBounds( entity, e => e.Angles ) is { } bounds
				&& Origin( entity.Get( "target" ) ) is { } destination && Origin( entity.Get( "landmark" ) ) is { } landmark
				&& ReachedLeaves( new BBox( bounds.Mins + destination - landmark, bounds.Maxs + destination - landmark ), pending ).Skybox )
				return true;
			Vector3? landing = null;
			if ( className == "trigger_teleport_relative" && ModelIndex( entity ) is int model )
				landing = new Transform( entity.Vector( "origin" ), Rotation.From( entity.Angles ) ).PointToWorld( (Models[model].Mins + Models[model].Maxs) * 0.5f ) + entity.Vector( "teleportoffset" );
			else if ( entity.Get( "origin" ) is not null && (className is "info_teleport_destination" or "point_teleport" || className is not null && playerStarts?.Contains( className ) == true
				|| entity.Get( "targetname" ) is { } name && targets.Contains( name )) )
				landing = entity.Vector( "origin" );
			if ( landing is { } position && leaves[FindLeaf( position )].Area == area )
				return true;
		}

		return false;

		Vector3? Origin( string name ) => string.IsNullOrEmpty( name ) ? null
			: Entities.FirstOrDefault( entity => string.Equals( entity.Get( "targetname" ), name, StringComparison.OrdinalIgnoreCase ) && entity.Get( "origin" ) is not null )?.Vector( "origin" );
	}

	internal void ReadSpatialData( Stream stream, long fileStart, (int offset, int length, int version, int uncompressedSize)[] lumps )
	{
		if ( leaves.Length > 0 )
			return;
		var nodeData = ReadRaw( stream, fileStart, lumps[5] );
		if ( nodeData.Length % 32 != 0 )
			throw new InvalidDataException( "Invalid BSP node lump for 3D skybox classification." );
		nodes = new BspNode[nodeData.Length / 32];
		for ( int i = 0; i < nodes.Length; i++ )
		{
			int offset = i * 32;
			nodes[i] = new BspNode( BitConverter.ToInt32( nodeData, offset ), BitConverter.ToInt32( nodeData, offset + 4 ), BitConverter.ToInt32( nodeData, offset + 8 ), BitConverter.ToUInt16( nodeData, offset + 24 ), BitConverter.ToUInt16( nodeData, offset + 26 ) );
			ValidateRange( nodes[i].FirstFace, nodes[i].FaceCount, Faces.Length, "Node faces" );
		}

		var leafData = ReadRaw( stream, fileStart, lumps[10], 1 );
		int stride = lumps[10].version == 0 ? 56 : 32;
		if ( leafData.Length == 0 || leafData.Length % stride != 0 )
			throw new InvalidDataException( "Invalid BSP leaf lump for 3D skybox classification." );
		leaves = new BspLeaf[leafData.Length / stride];
		leafWaterIds = new short[leaves.Length];
		leafFaces = ReadLump<ushort>( stream, fileStart, lumps[16] );
		for ( int i = 0; i < leaves.Length; i++ )
		{
			int offset = i * stride;
			var leaf = new BspLeaf( BitConverter.ToInt32( leafData, offset ), BitConverter.ToUInt16( leafData, offset + 6 ) & 0x1ff, BitConverter.ToUInt16( leafData, offset + 20 ), BitConverter.ToUInt16( leafData, offset + 22 ), BitConverter.ToInt16( leafData, offset + 4 ), BitConverter.ToUInt16( leafData, offset + 6 ) >> 9, BitConverter.ToUInt16( leafData, offset + 24 ), BitConverter.ToUInt16( leafData, offset + 26 ), new BBox( new Vector3( BitConverter.ToInt16( leafData, offset + 8 ), BitConverter.ToInt16( leafData, offset + 10 ), BitConverter.ToInt16( leafData, offset + 12 ) ), new Vector3( BitConverter.ToInt16( leafData, offset + 14 ), BitConverter.ToInt16( leafData, offset + 16 ), BitConverter.ToInt16( leafData, offset + 18 ) ) ) );
			ValidateRange( leaf.FirstFace, leaf.FaceCount, leafFaces.Length, "Leaf faces" );
			leaves[i] = leaf;
			leafWaterIds[i] = BitConverter.ToInt16( leafData, offset + 28 );
		}

		foreach ( var face in leafFaces )
			ValidateRange( face, 1, Faces.Length, "Leaf face index" );
		ValidateNodes();
	}

	void ClassifyDisplacements()
	{
		if ( DispInfos.Length == 0 || (activeSkyboxArea < 0 && ClusterCount == 0) ) return;
		displacementAreas = new int[DispInfos.Length];
		Span<Vector3> corners = stackalloc Vector3[4];
		var pending = new Stack<int>();
		var world = Models[0];
		for ( int i = world.FirstFace; i < world.FirstFace + world.FaceCount; i++ )
		{
			var face = Faces[i];
			if ( face.DispInfo < 0 )
				continue;
			var disp = DispInfos[face.DispInfo];
			GetDisplacementCorners( this, face, corners );
			int size = (1 << disp.Power) + 1;
			var bounds = default( BBox );
			for ( int y = 0; y < size; y++ )
				for ( int x = 0; x < size; x++ )
				{
					int vertex = x + y * size;
					var offset = DispVerts[disp.DispVertStart + vertex];
					var position = DisplacementBasePosition( corners, x / (float)(size - 1), y / (float)(size - 1) ) + offset.Vector * offset.Dist;
					if ( !IsFinite( position ) )
						throw new InvalidDataException( $"Displacement {face.DispInfo} has non-finite bounds." );
					bounds = vertex == 0 ? new BBox( position, position ) : bounds.AddPoint( position );
				}

			bounds = new BBox( bounds.Mins - Vector3.One, bounds.Maxs + Vector3.One );
			var reached = ReachedLeaves( bounds, pending );
			displacementAreas[face.DispInfo] = reached.Area;
			if ( activeSkyboxArea < 0 ) continue;
			skyboxFaces[i] = reached.Skybox && !reached.MainWorld;
			activeSkyboxFaces[i] = reached.ActiveSkybox;
		}
	}

	internal bool IsSkyboxBounds( BBox bounds, Stack<int> pending, out bool activeSkybox )
	{
		var reached = ReachedLeaves( bounds, pending );
		activeSkybox = reached.ActiveSkybox;
		return reached.Skybox && !reached.MainWorld;
	}

	// Which open leaves the box reaches: of a skybox area, of another area, and of the drawn skybox.
	internal (bool Skybox, bool MainWorld, bool ActiveSkybox, int Area) ReachedLeaves( BBox bounds, Stack<int> pending, List<int> indices = null )
	{
		bool skybox = false;
		bool mainWorld = false;
		bool activeSkybox = false;
		int area = 0;
		pending.Clear();
		pending.Push( Models[0].HeadNode );
		while ( pending.TryPop( out int index ) )
		{
			if ( index < 0 )
			{
				// Passing every node plane on the way down does not put the box inside the leaf.
				var leaf = leaves[-1 - index];
				if ( (leaf.Contents & 1) != 0 || !new BBox( leaf.Bounds.Mins - Vector3.One, leaf.Bounds.Maxs + Vector3.One ).Overlaps( bounds ) )
					continue;
				indices?.Add( -1 - index );
				if ( leaf.Cluster >= 0 && leaf.Area > 0 )
					area = area == 0 || area == leaf.Area ? leaf.Area : -1;
				mainWorld |= !skyboxAreas.Contains( leaf.Area );
				skybox |= skyboxAreas.Contains( leaf.Area );
				activeSkybox |= IsActiveSkyboxLeaf( leaf );
				continue;
			}

			var node = nodes[index];
			var plane = Planes[node.Plane];
			int sides;
			if ( plane.Type is >= 0 and < 3 )
			{
				float min = plane.Type == 0 ? bounds.Mins.x : plane.Type == 1 ? bounds.Mins.y : bounds.Mins.z;
				float max = plane.Type == 0 ? bounds.Maxs.x : plane.Type == 1 ? bounds.Maxs.y : bounds.Maxs.z;
				sides = plane.Dist <= min ? 1 : plane.Dist >= max ? 2 : 3;
			}
			else
			{
				var leading = new Vector3( plane.Normal.x < 0 ? bounds.Mins.x : bounds.Maxs.x, plane.Normal.y < 0 ? bounds.Mins.y : bounds.Maxs.y, plane.Normal.z < 0 ? bounds.Mins.z : bounds.Maxs.z );
				var trailing = new Vector3( plane.Normal.x < 0 ? bounds.Maxs.x : bounds.Mins.x, plane.Normal.y < 0 ? bounds.Maxs.y : bounds.Mins.y, plane.Normal.z < 0 ? bounds.Maxs.z : bounds.Mins.z );
				sides = Vector3.Dot( leading, plane.Normal ) >= plane.Dist ? 1 : 0;
				if ( Vector3.Dot( trailing, plane.Normal ) < plane.Dist )
					sides |= 2;
			}

			if ( (sides & 1) != 0 )
				pending.Push( node.Front );
			if ( (sides & 2) != 0 )
				pending.Push( node.Back );
		}

		return (skybox, mainWorld, activeSkybox, area);
	}

	public void FilterSkyboxPhysics( List<BspPhysicsHull> hulls, List<BspPhysicsMesh> meshes )
	{
		var pending = new Stack<int>();
		Split( hulls, meshes, bounds => SkyCamera is not null && ReachedLeaves( bounds, pending ).ActiveSkybox );
	}

	// Keeps what reaches open space of the main world and returns the rest: the skybox room and what lies buried in solid.
	public (List<BspPhysicsHull> Hulls, List<BspPhysicsMesh> Meshes, List<BspPhysicsFluid> Fluids) SplitMainWorldPhysics( List<BspPhysicsHull> hulls, List<BspPhysicsMesh> meshes, List<BspPhysicsFluid> fluids )
	{
		var pending = new Stack<int>();
		bool MainWorld( BBox bounds ) => ReachedLeaves( bounds, pending ).MainWorld;
		var (restHulls, restMeshes) = Split( hulls, meshes, MainWorld );
		var restFluids = new List<BspPhysicsFluid>();
		foreach ( var fluid in fluids )
		{
			var (rest, _) = Split( fluid.Hulls, [], MainWorld );
			if ( rest.Count == 0 )
				continue;
			var other = new BspPhysicsFluid( fluid.Plane, fluid.Velocity, fluid.SurfaceName, fluid.IsSlime );
			other.Hulls.AddRange( rest );
			restFluids.Add( other );
		}

		fluids.RemoveAll( fluid => fluid.Hulls.Count == 0 );
		return (restHulls, restMeshes, restFluids);
	}

	static (List<BspPhysicsHull> Hulls, List<BspPhysicsMesh> Meshes) Split( List<BspPhysicsHull> hulls, List<BspPhysicsMesh> meshes, Func<BBox, bool> keep )
	{
		var restHulls = new List<BspPhysicsHull>();
		hulls.RemoveAll( hull =>
		{
			if ( Keep( CollectionsMarshal.AsSpan( hull.Vertices ) ) )
				return false;
			restHulls.Add( hull );
			return true;
		} );
		var restMeshes = new List<BspPhysicsMesh>();
		Span<Vector3> triangle = stackalloc Vector3[3];
		for ( int index = meshes.Count - 1; index >= 0; index-- )
		{
			var source = meshes[index];
			var kept = new BspPhysicsMesh { SurfaceName = source.SurfaceName, Kind = source.Kind };
			var rest = new BspPhysicsMesh { SurfaceName = source.SurfaceName, Kind = source.Kind };
			var keptVertices = new Dictionary<uint, uint>();
			var restVertices = new Dictionary<uint, uint>();
			for ( int offset = 0; offset < source.Indices.Count; offset += 3 )
			{
				for ( int corner = 0; corner < 3; corner++ )
					triangle[corner] = source.Vertices[(int)source.Indices[offset + corner]];
				bool keepTriangle = Keep( triangle );
				var target = keepTriangle ? kept : rest;
				var vertices = keepTriangle ? keptVertices : restVertices;
				target.SurfaceNames.Add( source.SurfaceNames[offset / 3] );
				for ( int corner = 0; corner < 3; corner++ )
				{
					uint original = source.Indices[offset + corner];
					if ( !vertices.TryGetValue( original, out uint output ) )
					{
						output = (uint)target.Vertices.Count;
						vertices.Add( original, output );
						target.Vertices.Add( source.Vertices[(int)original] );
					}

					target.Indices.Add( output );
				}
			}

			if ( rest.Indices.Count > 0 )
				restMeshes.Add( rest );
			if ( kept.Indices.Count == 0 )
				meshes.RemoveAt( index );
			else
				meshes[index] = kept;
		}

		return (restHulls, restMeshes);

		// Padded so a surface lying on a BSP plane still reaches the leaves on both sides of it.
		bool Keep( ReadOnlySpan<Vector3> vertices )
		{
			if ( vertices.IsEmpty )
				return false;
			var bounds = new BBox( vertices[0], vertices[0] );
			foreach ( var vertex in vertices )
				bounds = bounds.AddPoint( vertex );
			return keep( new BBox( bounds.Mins - Vector3.One, bounds.Maxs + Vector3.One ) );
		}
	}

	internal int FindLeaf( Vector3 position ) => FindLeaf( position, Models[0].HeadNode );

	internal int ModelCenterContents( BspModel model ) => leaves[FindLeaf( (model.Mins + model.Maxs) * 0.5f, model.HeadNode )].Contents;

	int FindLeaf( Vector3 position, int index )
	{
		while ( index >= 0 )
		{
			var node = nodes[index];
			var plane = Planes[node.Plane];
			float distance = plane.Type switch
			{
				0 => position.x - plane.Dist,
				1 => position.y - plane.Dist,
				2 => position.z - plane.Dist,
				_ => Vector3.Dot( position, plane.Normal ) - plane.Dist
			};
			index = distance < 0 ? node.Back : node.Front;
		}

		return -1 - index;
	}

	internal void ValidateNodes()
	{
		foreach ( var model in Models )
			ValidateChild( model.HeadNode );
		foreach ( var node in nodes )
		{
			ValidateRange( node.Plane, 1, Planes.Length, "Node plane" );
			ValidateChild( node.Front );
			ValidateChild( node.Back );
		}

		var states = new byte[nodes.Length];
		var pending = new Stack<(int Index, bool Exit)>();
		for ( int root = 0; root < nodes.Length; root++ )
		{
			pending.Push( (root, false) );
			while ( pending.TryPop( out var entry ) )
			{
				if ( entry.Index < 0 )
					continue;
				if ( entry.Exit )
				{
					states[entry.Index] = 2;
					continue;
				}

				if ( states[entry.Index] == 2 )
					continue;
				if ( states[entry.Index] == 1 )
					throw new InvalidDataException( "BSP node tree contains a cycle." );
				states[entry.Index] = 1;
				var node = nodes[entry.Index];
				pending.Push( (entry.Index, true) );
				pending.Push( (node.Back, false) );
				pending.Push( (node.Front, false) );
			}
		}

		void ValidateChild( int child )
		{
			if ( child >= 0 )
				ValidateRange( child, 1, nodes.Length, "Node child" );
			else
				ValidateRange( -1L - child, 1, leaves.Length, "Node leaf" );
		}
	}
}
