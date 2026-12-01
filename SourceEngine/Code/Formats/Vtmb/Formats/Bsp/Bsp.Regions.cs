using System;

namespace Source1.Vtmb;

/// <summary>
/// Sealed regions: the BSP areas that areaportals join, each drawn only while the camera stands in it. Retail never draws
/// one sealed region from another because no visibility cluster sees across, but s&amp;box has no PVS and the sky faces
/// that seal them are not drawn, so la_hub_1's sewer (area 7, no areaportals) floats over the street. Area 0 holds the
/// leaves outside the map and the 3D skybox area is drawn by its own pass; neither is a region.
/// </summary>
internal partial class BspFile
{
	/// <summary>Each area's region, the lowest area in its areaportal group, or -1 for area 0, the skybox, or a map with one region.</summary>
	private int[] _areaRegions = [];
	private int[] _faceRegions = [];

	/// <summary>Every region of the map; empty when there is nothing to hide.</summary>
	public int[] Regions { get; private set; } = [];

	/// <summary>
	/// The regions that see a sky face. Retail draws the 3D skybox only through sky faces in view, so a region without
	/// any (la_hub_1's sewer) never shows it, though the scaled skybox here passes right through it.
	/// </summary>
	public int[] SkyRegions { get; private set; } = [];

	/// <summary>
	/// <c>darea_t</c> (lump 20) is <c>numareaportals</c>, <c>firstareaportal</c>; <c>dareaportal_t</c> (lump 21) is portal
	/// key, other area, first clip vertex and clip vertex count as ushorts, then the plane.
	/// </summary>
	private void ReadRegions( Stream stream, long fileStart, (int offset, int length, int version)[] lumps )
	{
		var areaData = ReadRaw( stream, fileStart, lumps[20] );
		var portalData = ReadRaw( stream, fileStart, lumps[21] );
		if ( areaData.Length % 8 != 0 || portalData.Length % 12 != 0 )
			throw new InvalidDataException( "Invalid BSP area or areaportal lump." );
		var areaCount = areaData.Length / 8;
		var portalCount = portalData.Length / 12;
		if ( areaCount < 2 || Leaves.Length == 0 )
			return;
		foreach ( var leaf in Leaves )
			ValidateRange( leaf.Area, 1, areaCount, "Leaf area" );

		var group = new int[areaCount];
		for ( var i = 0; i < areaCount; i++ )
			group[i] = i;
		int Find( int area )
		{
			while ( group[area] != area )
				area = group[area] = group[group[area]];
			return area;
		}

		for ( var area = 1; area < areaCount; area++ )
		{
			var count = BitConverter.ToInt32( areaData, area * 8 );
			var first = BitConverter.ToInt32( areaData, area * 8 + 4 );
			ValidateRange( first, count, portalCount, "Area portals" );
			for ( var portal = first; portal < first + count; portal++ )
			{
				var other = BitConverter.ToUInt16( portalData, portal * 12 + 2 );
				ValidateRange( other, 1, areaCount, "Areaportal area" );
				if ( other == 0 )
					continue;
				// The lower area becomes the root, so a region is named by its lowest area.
				int a = Find( area ), b = Find( other );
				if ( a != b )
					group[Math.Max( a, b )] = Math.Min( a, b );
			}
		}

		var skyboxGroup = SkyboxArea > 0 ? Find( SkyboxArea ) : -1;
		var regions = new int[areaCount];
		for ( var area = 0; area < areaCount; area++ )
		{
			var root = Find( area );
			regions[area] = area == 0 || root == skyboxGroup ? -1 : root;
		}

		var distinct = regions.Where( region => region >= 0 ).Distinct().Order().ToArray();
		if ( distinct.Length < 2 )
			return;
		_areaRegions = regions;
		Regions = distinct;
		ClassifyFaceRegions();
	}

	/// <summary>The region of an area, or -1 for area 0, the skybox, or when the map has no regions.</summary>
	public int AreaRegion( int area ) => area >= 0 && area < _areaRegions.Length ? _areaRegions[area] : -1;

	/// <summary>The region model 0's face is seen from, or -1 when it is seen from more than one (or only from outside the map).</summary>
	public int FaceRegion( int face ) => face >= 0 && face < _faceRegions.Length ? _faceRegions[face] : -1;

	/// <summary>
	/// A face belongs to the region whose leaves list it. Leaves outside the map (area 0) list the back of the outer shell too,
	/// so they are ignored. Displacements are not in the leaf lists and go by their bounds instead.
	/// </summary>
	private void ClassifyFaceRegions()
	{
		const int unset = -2;
		var faces = new int[Faces.Length];
		Array.Fill( faces, unset );
		var skyRegions = new HashSet<int>();
		foreach ( var leaf in Leaves )
		{
			if ( (leaf.Contents & BspContents.Solid) != 0 || leaf.Area == 0 )
				continue;
			var region = AreaRegion( leaf.Area );
			for ( var i = leaf.FirstFace; i < leaf.FirstFace + leaf.FaceCount; i++ )
			{
				var index = LeafFaces[i];
				ref var face = ref faces[index];
				face = face == unset || face == region ? region : -1;
				var texInfo = Faces[index].TexInfo;
				if ( region >= 0 && texInfo >= 0 && texInfo < TexInfos.Length && (TexInfos[texInfo].Flags & (BspSurfaceFlags.Sky | BspSurfaceFlags.Sky2D)) != 0 )
					skyRegions.Add( region );
			}
		}
		SkyRegions = skyRegions.Order().ToArray();

		var pending = new Stack<int>();
		var world = Models[0];
		for ( var i = world.FirstFace; i < world.FirstFace + world.FaceCount; i++ )
			if ( Faces[i].DispInfo >= 0 )
				faces[i] = RegionInBounds( DisplacementBounds( Faces[i] ), pending );

		for ( var i = 0; i < faces.Length; i++ )
			if ( faces[i] == unset )
				faces[i] = -1;
		_faceRegions = faces;
	}

	/// <summary>
	/// The region at <paramref name="position"/>. An entity's origin is often inside a wall or just outside the map (an
	/// infodecal, a rope end), so those look at the leaves within <paramref name="probe"/> units instead.
	/// </summary>
	public int RegionAt( Vector3 position, float probe = 32 )
	{
		if ( Regions.Length == 0 )
			return -1;
		var leaf = Leaves[FindLeaf( position )];
		if ( (leaf.Contents & BspContents.Solid) == 0 && leaf.Area != 0 )
			return AreaRegion( leaf.Area );
		var pending = new Stack<int>();
		var region = RegionInBounds( new BBox( position - probe, position + probe ), pending );
		return region >= 0 ? region : RegionInBounds( new BBox( position - probe * 4, position + probe * 4 ), pending );
	}

	/// <summary>A static or detail prop's region from the leaves it was compiled into, else from its origin.</summary>
	public int PropRegion( MapProp prop )
	{
		if ( Regions.Length == 0 )
			return -1;
		if ( prop.Leaves is not { Length: > 0 } )
			return RegionAt( prop.Position );
		var found = -1;
		foreach ( var index in prop.Leaves )
		{
			if ( index >= Leaves.Length )
				continue;
			var leaf = Leaves[index];
			if ( (leaf.Contents & BspContents.Solid) != 0 || leaf.Area == 0 )
				continue;
			var region = AreaRegion( leaf.Area );
			if ( region < 0 || (found >= 0 && found != region) )
				return -1;
			found = region;
		}
		return found >= 0 ? found : RegionAt( prop.Position );
	}

	/// <summary>The one region the open leaves inside <paramref name="bounds"/> belong to, or -1 for none, several, or the skybox.</summary>
	private int RegionInBounds( BBox bounds, Stack<int> pending )
	{
		var found = -1;
		pending.Clear();
		pending.Push( Models[0].HeadNode );
		while ( pending.TryPop( out var index ) )
		{
			if ( index < 0 )
			{
				var leaf = Leaves[-1 - index];
				if ( (leaf.Contents & BspContents.Solid) != 0 || leaf.Area == 0 )
					continue;
				var region = AreaRegion( leaf.Area );
				if ( region < 0 || (found >= 0 && found != region) )
					return -1;
				found = region;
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
		return found;
	}

	/// <summary>
	/// The world tree reduced to the planes that separate regions, for <see cref="SourceRegionMap"/>. Solid leaves, area 0
	/// and the skybox come out as -1, which the camera treats as "still where it was", so clipping into a wall shows no flash.
	/// </summary>
	internal (List<(Vector4 Plane, int Front, int Back)> Nodes, int Root) BuildRegionTree()
	{
		if ( Regions.Length == 0 )
			return ([], -1);
		return ReduceLeafTree( leafIndex =>
		{
			var leaf = Leaves[leafIndex];
			return (leaf.Contents & BspContents.Solid) != 0 || leaf.Area == 0 ? -1 : AreaRegion( leaf.Area );
		} );
	}

	/// <summary>
	/// The world BSP reduced to a tree whose leaves carry <paramref name="leafValue"/> (-1 or above). A node whose sides
	/// come out the same collapses into that side, so only the planes that separate different values are kept. A child
	/// is a node index, or <c>-value - 2</c> for a value (-1 stays -1).
	/// </summary>
	internal (List<(Vector4 Plane, int Front, int Back)> Nodes, int Root) ReduceLeafTree( Func<int, int> leafValue )
	{
		var result = new List<(Vector4 Plane, int Front, int Back)>();
		var mapped = new Dictionary<int, int>();
		var visiting = new HashSet<int>();
		var pending = new Stack<(int Index, bool Visited)>();
		pending.Push( (Models[0].HeadNode, false) );
		while ( pending.TryPop( out var entry ) )
		{
			if ( mapped.ContainsKey( entry.Index ) ) continue;
			if ( entry.Index < 0 )
			{
				var value = leafValue( -entry.Index - 1 );
				mapped[entry.Index] = value >= 0 ? -value - 2 : -1;
				continue;
			}
			var node = Nodes[entry.Index];
			if ( !entry.Visited )
			{
				if ( !visiting.Add( entry.Index ) )
					throw new InvalidDataException( "Cyclic BSP tree." );
				pending.Push( (entry.Index, true) );
				pending.Push( (node.Front, false) );
				pending.Push( (node.Back, false) );
				continue;
			}
			visiting.Remove( entry.Index );
			int front = mapped[node.Front], back = mapped[node.Back];
			if ( front == back )
			{
				mapped[entry.Index] = front;
				continue;
			}
			var plane = Planes[node.Plane];
			mapped[entry.Index] = result.Count;
			result.Add( (new Vector4( plane.Normal, plane.Dist ), front, back) );
		}
		return (result, mapped[Models[0].HeadNode]);
	}
}
