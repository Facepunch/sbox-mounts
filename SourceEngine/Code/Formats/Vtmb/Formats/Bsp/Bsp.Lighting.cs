using System;
using static Source1.Vtmb.BspWorldLightType;

namespace Source1.Vtmb;

/// <summary>
/// How Bloodlines lights a model (<c>lightcache.cpp</c>): an ambient cube from 162 rays that read the average luxel of the
/// surface they hit times its reflectivity, or the sky ambient for sky (<c>r_radiosity 2</c>), plus the
/// <c>r_worldlights</c> strongest visible lights. Weaker lights fold into the cube. Ported from the SourceEngine mount,
/// which builds the same thing from the leaf ambient lump Bloodlines' VBSP 17 maps don't have.
/// </summary>
internal partial class BspFile
{
	/// <summary>Lump 4, <c>dvis_t</c>: cluster count, then a PVS/PAS offset pair per cluster.</summary>
	internal byte[] Visibility = [];

	internal const int OpaqueContents = BspContents.Solid | 0x80 | 0x4000; // MASK_OPAQUE: solid, opaque, moveable
	private const int SkyFlags = BspSurfaceFlags.Sky | BspSurfaceFlags.Sky2D;
	private const float CoordExtent = 32768 * 1.74f;

	internal BBox LeafBounds( int leaf )
	{
		int offset = leaf * 32;
		Vector3 Read( int at ) => new( BitConverter.ToInt16( _leafData, at ), BitConverter.ToInt16( _leafData, at + 2 ), BitConverter.ToInt16( _leafData, at + 4 ) );
		return new BBox( Read( offset + 8 ), Read( offset + 14 ) );
	}

	private (int First, int Count) LeafBrushRange( int leaf ) =>
		(BitConverter.ToUInt16( _leafData, leaf * 32 + 24 ), BitConverter.ToUInt16( _leafData, leaf * 32 + 26 ));

	internal int BrushCount => _brushData.Length / 12;

	internal byte[] ReadPvs( int cluster )
	{
		if ( Visibility.Length < 4 || cluster < 0 )
			return null;
		int clusters = BitConverter.ToInt32( Visibility );
		if ( cluster >= clusters || 4 + (long)clusters * 8 > Visibility.Length )
			return null;
		int offset = BitConverter.ToInt32( Visibility, 4 + cluster * 8 );
		var result = new byte[(clusters + 7) / 8];
		for ( int index = 0; index < result.Length && offset < Visibility.Length; )
		{
			byte value = Visibility[offset++];
			if ( value != 0 )
			{
				result[index++] = value;
				continue;
			}
			if ( offset >= Visibility.Length )
				break;
			index += Visibility[offset++];
		}
		return result;
	}

	internal static bool InPvs( byte[] pvs, int cluster ) =>
		pvs is null || cluster >= 0 && cluster / 8 < pvs.Length && (pvs[cluster / 8] & (1 << (cluster & 7))) != 0;

	internal sealed record LightingDisplacement( BBox Bounds, Vector3[] Positions, int[] Indices, int Face );
	private List<LightingDisplacement> _lightingDisplacements;

	internal List<LightingDisplacement> LightingDisplacements
	{
		get
		{
			if ( _lightingDisplacements is not null )
				return _lightingDisplacements;
			var result = new List<LightingDisplacement>();
			Span<Vector3> corners = stackalloc Vector3[4];
			for ( int index = Models[0].FirstFace; index < Models[0].FirstFace + Models[0].FaceCount; index++ )
			{
				var face = Faces[index];
				if ( face.DispInfo < 0 || face.NumEdges != 4 )
					continue;
				var disp = DispInfos[face.DispInfo];
				int size = (1 << disp.Power) + 1;
				BspGeometry.GetDisplacementCorners( this, face, corners );
				var positions = new Vector3[size * size];
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				for ( int y = 0; y < size; y++ )
					for ( int x = 0; x < size; x++ )
					{
						int vertex = x + y * size;
						var offset = DispVerts[disp.DispVertStart + vertex];
						positions[vertex] = BspGeometry.DisplacementBasePosition( corners, x / (float)(size - 1), y / (float)(size - 1) ) + offset.Vector * offset.Dist;
						min = Vector3.Min( min, positions[vertex] );
						max = Vector3.Max( max, positions[vertex] );
					}
				var indices = new List<int>();
				BspGeometry.AddDisplacementIndices( indices, 0, size, BspGeometry.DisplacementTriangleTags( this, disp ) );
				result.Add( new LightingDisplacement( new BBox( min - Vector3.One, max + Vector3.One ), positions, [.. indices], index ) );
			}
			return _lightingDisplacements = result;
		}
	}

	/// <summary>A face's light as <c>ComputeLightmapColorFromAverage</c> sees it: each style's average luxel at its style value.</summary>
	private Vector3 AverageFaceLight( in BspFace face, float[] styles )
	{
		var color = Vector3.Zero;
		for ( int i = 0; i < BspFace.MaxStyles; i++ )
		{
			int style = face.Style( i );
			if ( style == 255 )
				break;
			color += face.AverageLight( i ) * (style < styles.Length ? styles[style] : 1);
		}
		return color;
	}

	internal Vector3[] BuildFaceRadiance( float[] styles )
	{
		var radiance = new Vector3[Faces.Length];
		for ( var i = 0; i < Faces.Length; i++ )
		{
			var face = Faces[i];
			if ( face.TexInfo >= 0 && face.LightOffset >= 0 && face.Style( 0 ) != 255 )
				radiance[i] = AverageFaceLight( face, styles ) * TexDatas[TexInfos[face.TexInfo].TexData].Reflectivity;
		}
		return radiance;
	}

	/// <summary><c>R_LightVec</c> followed by <c>ComputeAmbientFromSurface</c>: the light a ray brings back from what it hits.</summary>
	internal Vector3 TraceRadiance( Vector3 start, Vector3 delta, Vector3 sky, Vector3[] faceRadiance )
	{
		int found = -1;
		bool foundSky = false;
		float closest = 1;
		Visit( Models[0].HeadNode, 0, 1 );
		foreach ( var disp in LightingDisplacements )
		{
			var surface = Faces[disp.Face];
			if ( surface.LightOffset < 0 || surface.Style( 0 ) == 255 || (TexInfos[surface.TexInfo].Flags & (BspSurfaceFlags.NoDraw | BspSurfaceFlags.Warp | BspSurfaceFlags.NoLight | SkyFlags)) != 0 )
				continue;
			if ( !Intersects( disp.Bounds, start, delta, closest ) )
				continue;
			for ( int index = 0; index < disp.Indices.Length; index += 3 )
			{
				if ( !Triangle( start, delta, disp.Positions[disp.Indices[index]], disp.Positions[disp.Indices[index + 1]], disp.Positions[disp.Indices[index + 2]], out float fraction ) || fraction >= closest )
					continue;
				closest = fraction;
				found = disp.Face;
			}
		}

		if ( found < 0 )
			return foundSky ? sky : Vector3.Zero;
		return faceRadiance[found];

		void Surface( int index, float fraction, bool leafFace )
		{
			var face = Faces[index];
			if ( face.TexInfo < 0 )
				return;
			var info = TexInfos[face.TexInfo];
			if ( (info.Flags & SkyFlags) != 0 )
			{
				foundSky = true;
				return;
			}
			if ( fraction >= closest || face.DispInfo >= 0 || face.LightOffset < 0 || face.Style( 0 ) == 255
				|| (info.Flags & (BspSurfaceFlags.NoDraw | BspSurfaceFlags.Warp | BspSurfaceFlags.NoLight)) != 0 )
				return;
			var plane = Planes[face.PlaneNum];
			if ( leafFace && Vector3.Dot( delta, plane.Normal ) * (face.Side == 0 ? 1 : -1) >= 0 )
				return;
			var point = start + delta * fraction;
			float s = Vector3.Dot( point, new Vector3( info.LightmapVecsS.x, info.LightmapVecsS.y, info.LightmapVecsS.z ) ) + info.LightmapVecsS.w - face.LightmapMinsS;
			float t = Vector3.Dot( point, new Vector3( info.LightmapVecsT.x, info.LightmapVecsT.y, info.LightmapVecsT.z ) ) + info.LightmapVecsT.w - face.LightmapMinsT;
			if ( s < 0 || t < 0 || s > face.LightmapSizeS || t > face.LightmapSizeT )
				return;
			found = index;
			closest = fraction;
		}

		void Visit( int index, float from, float to )
		{
			if ( from >= closest )
				return;
			if ( index < 0 )
			{
				var leaf = Leaves[-1 - index];
				for ( int entry = leaf.FirstFace; entry < leaf.FirstFace + leaf.FaceCount; entry++ )
				{
					int faceIndex = LeafFaces[entry];
					var face = Faces[faceIndex];
					if ( face.OnNode != 0 || face.DispInfo >= 0 )
						continue;
					var plane = Planes[face.PlaneNum];
					float denominator = Vector3.Dot( delta, plane.Normal );
					if ( denominator == 0 )
						continue;
					float fraction = (plane.Dist - Vector3.Dot( start, plane.Normal )) / denominator;
					if ( fraction >= from && fraction <= to )
						Surface( faceIndex, fraction, true );
				}
				return;
			}

			var node = Nodes[index];
			var split = Planes[node.Plane];
			float distance = Vector3.Dot( start, split.Normal ) - split.Dist;
			float rate = Vector3.Dot( delta, split.Normal );
			float first = distance + rate * from, last = distance + rate * to;
			if ( first >= 0 && last >= 0 )
			{
				Visit( node.Front, from, to );
				return;
			}
			if ( first < 0 && last < 0 )
			{
				Visit( node.Back, from, to );
				return;
			}
			float mid = Math.Clamp( -distance / rate, from, to );
			Visit( first < 0 ? node.Back : node.Front, from, mid );
			for ( int face = node.FirstFace; face < node.FirstFace + node.FaceCount; face++ )
				Surface( face, mid, false );
			Visit( first < 0 ? node.Front : node.Back, mid, to );
		}
	}

	/// <summary>The first opaque brush or displacement along a ray, and whether that brush side is sky.</summary>
	internal (float Fraction, bool Sky) TraceOpaque( Vector3 start, Vector3 delta, BspLightingContext lighting )
	{
		float closest = 1;
		bool sky = false;
		int generation = lighting.BeginTrace( BrushCount );
		Visit( Models[0].HeadNode, 0, 1 );
		foreach ( var disp in LightingDisplacements )
		{
			if ( (DispInfos[Faces[disp.Face].DispInfo].Contents & OpaqueContents) == 0 || !Intersects( disp.Bounds, start, delta, closest ) )
				continue;
			for ( int index = 0; index < disp.Indices.Length; index += 3 )
				if ( Triangle( start, delta, disp.Positions[disp.Indices[index]], disp.Positions[disp.Indices[index + 1]], disp.Positions[disp.Indices[index + 2]], out float fraction ) && fraction < closest )
				{
					closest = fraction;
					sky = false;
				}
		}
		return (closest, sky);

		void Visit( int index, float from, float to )
		{
			if ( from >= closest )
				return;
			if ( index < 0 )
			{
				var (firstBrush, brushCount) = LeafBrushRange( -1 - index );
				for ( int entry = firstBrush; entry < firstBrush + brushCount && entry < _leafBrushes.Length; entry++ )
				{
					int brushIndex = _leafBrushes[entry];
					if ( brushIndex >= BrushCount || !lighting.VisitBrush( brushIndex, generation ) )
						continue;
					int brush = brushIndex * 12;
					if ( (BitConverter.ToInt32( _brushData, brush + 8 ) & OpaqueContents) == 0 )
						continue;
					int firstSide = BitConverter.ToInt32( _brushData, brush );
					int sideCount = BitConverter.ToInt32( _brushData, brush + 4 );
					if ( sideCount <= 0 || (firstSide + sideCount) * 8L > _brushSideData.Length )
						continue;
					float enter = -1, leave = 1;
					int texture = -1;
					bool outside = false, missed = false;
					for ( int sideIndex = firstSide; sideIndex < firstSide + sideCount; sideIndex++ )
					{
						var plane = Planes[BitConverter.ToUInt16( _brushSideData, sideIndex * 8 )];
						float first = Vector3.Dot( start, plane.Normal ) - plane.Dist;
						float last = first + Vector3.Dot( delta, plane.Normal );
						outside |= first > 0;
						if ( first > 0 && last > 0 )
						{
							missed = true;
							break;
						}
						if ( first <= 0 && last <= 0 )
							continue;
						if ( first > last )
						{
							float fraction = (first - 0.03125f) / (first - last);
							if ( fraction > enter )
							{
								enter = fraction;
								texture = BitConverter.ToInt16( _brushSideData, sideIndex * 8 + 2 );
							}
						}
						else
							leave = Math.Min( leave, (first + 0.03125f) / (first - last) );
					}
					if ( missed || outside && (enter >= leave || enter < -0.03125f) )
						continue;
					float hit = outside ? Math.Max( 0, enter ) : 0;
					if ( hit >= closest )
						continue;
					closest = hit;
					sky = texture >= 0 && texture < TexInfos.Length && (TexInfos[texture].Flags & SkyFlags) != 0;
				}
				return;
			}

			var node = Nodes[index];
			var split = Planes[node.Plane];
			float distance = Vector3.Dot( start, split.Normal ) - split.Dist;
			float rate = Vector3.Dot( delta, split.Normal );
			float firstDistance = distance + rate * from, lastDistance = distance + rate * to;
			if ( firstDistance >= 0 && lastDistance >= 0 )
			{
				Visit( node.Front, from, to );
				return;
			}
			if ( firstDistance < 0 && lastDistance < 0 )
			{
				Visit( node.Back, from, to );
				return;
			}
			float mid = Math.Clamp( -distance / rate, from, to );
			Visit( firstDistance < 0 ? node.Back : node.Front, from, mid );
			Visit( firstDistance < 0 ? node.Front : node.Back, mid, to );
		}
	}

	/// <summary><c>ComputeAmbientFromSphericalSamples</c>: 162 rays folded onto the six cube axes by their cosine.</summary>
	internal void AmbientCube( Vector3 origin, Vector3 sky, Vector3[] faceRadiance, Span<Vector3> cube )
	{
		Span<float> weights = stackalloc float[6];
		cube.Clear();
		foreach ( var direction in ModelLighting.AmbientDirections )
		{
			var radiance = TraceRadiance( origin, direction * CoordExtent, sky, faceRadiance );
			for ( int side = 0; side < 6; side++ )
			{
				float weight = Math.Max( 0, Vector3.Dot( direction, ModelLighting.Axes[side] ) );
				weights[side] += weight;
				cube[side] += radiance * weight;
			}
		}
		for ( int side = 0; side < 6; side++ )
			cube[side] /= weights[side];
	}

	/// <summary>The light reaching <paramref name="position"/> as a multiple of the light's intensity, zero when a brush blocks it.</summary>
	internal float LightStrength( in BspWorldLight light, Vector3 position, float[] styles, BspLightingContext lighting )
	{
		if ( light.Type == SkyLight )
		{
			var hit = TraceOpaque( position, -light.Normal * CoordExtent, lighting );
			return hit.Fraction < 1 && hit.Sky ? 1 : 0;
		}
		if ( !ModelLighting.TouchesLightingBucket( light, position ) )
			return 0;
		var direction = (light.Origin - position).Normal;
		float strength = styles[light.Style] * ModelLighting.Angular( light, direction ) * ModelLighting.Falloff( light, position );
		if ( strength <= 0 || light.Type != BspWorldLightType.Surface && strength * light.Intensity.Length < 0.0002f )
			return 0;
		float distance = (light.Origin - position).Length;
		if ( light.Type != QuakeLight && distance > ModelLighting.Radius( light ) )
			return 0;
		return distance > distance * TraceOpaque( light.Origin, position - light.Origin, lighting ).Fraction + 8 ? 0 : strength;
	}

	internal static bool Intersects( BBox bounds, Vector3 start, Vector3 delta, float maximum )
	{
		float first = 0, last = maximum;
		for ( int axis = 0; axis < 3; axis++ )
		{
			if ( delta[axis] == 0 )
			{
				if ( start[axis] < bounds.Mins[axis] || start[axis] > bounds.Maxs[axis] )
					return false;
				continue;
			}
			float a = (bounds.Mins[axis] - start[axis]) / delta[axis], b = (bounds.Maxs[axis] - start[axis]) / delta[axis];
			first = Math.Max( first, Math.Min( a, b ) );
			last = Math.Min( last, Math.Max( a, b ) );
			if ( first > last )
				return false;
		}
		return true;
	}

	internal static bool Triangle( Vector3 start, Vector3 delta, Vector3 a, Vector3 b, Vector3 c, out float fraction )
	{
		var ab = b - a;
		var ac = c - a;
		var cross = Vector3.Cross( delta, ac );
		float determinant = Vector3.Dot( ab, cross );
		fraction = 1;
		if ( Math.Abs( determinant ) < 0.000001f )
			return false;
		var offset = start - a;
		float u = Vector3.Dot( offset, cross ) / determinant;
		var perpendicular = Vector3.Cross( offset, ab );
		float v = Vector3.Dot( delta, perpendicular ) / determinant;
		if ( u < 0 || v < 0 || u + v > 1 )
			return false;
		fraction = Vector3.Dot( ac, perpendicular ) / determinant;
		return fraction >= 0 && fraction < 1;
	}
}

/// <summary>Per-thread scratch for <see cref="BspFile.TraceOpaque"/>: a brush shared by several leaves is tested once per ray.</summary>
internal sealed class BspLightingContext
{
	private int[] _brushVisits = [];
	private int _generation;

	internal int BeginTrace( int brushCount )
	{
		if ( _brushVisits.Length != brushCount )
		{
			_brushVisits = new int[brushCount];
			_generation = 0;
		}
		if ( _generation == int.MaxValue )
		{
			Array.Clear( _brushVisits );
			_generation = 0;
		}
		return ++_generation;
	}

	internal bool VisitBrush( int index, int generation )
	{
		if ( _brushVisits[index] == generation )
			return false;
		_brushVisits[index] = generation;
		return true;
	}
}
