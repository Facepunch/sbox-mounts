using System;
using System.IO;
using GoldSrc.Bsp;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private int _lightmapPageSize = 2048;

	/// <summary>
	/// GoldSrc lightmaps sample one luxel every 16 world units.
	/// </summary>
	private const int LuxelSize = 16;

	private readonly List<Texture[]> _lightmapPages = [];
	private FaceSurface[] _surfaces;

	private struct FaceSurface
	{
		public float UMin;
		public float VMin;
		public Vector2 Offset;
		public Vector2 Size;
		public int Page;
	}

	/// <summary>
	/// Measures every face's lightmap extents, packs them into atlas pages and copies the
	/// RGB samples (one block per active lightstyle) into the three style-channel textures.
	/// </summary>
	private void CreateSurfaces( BspFile bsp )
	{
		var faceCount = bsp.Faces.Length;
		_surfaces = new FaceSurface[faceCount];
		// Some retail BSPs were compiled without lighting and left zero offsets on their faces.
		if ( bsp.Lighting.Length == 0 ) return;

		Sandbox.Utility.Parallel.For( 0, faceCount, faceIndex =>
		{
			var face = bsp.Faces[faceIndex];
			if ( face.LightmapOffset < 0 ) return;
			var surface = MeasureSurface( bsp, faceIndex, false );

			// Older compilers rounded texture projections only after the complete dot product.
			// Use that extent only when it matches the bytes between successive lightmap offsets.
			int next = faceIndex + 1;
			while ( next < faceCount && bsp.Faces[next].LightmapOffset < 0 ) next++;
			int end = next < faceCount ? bsp.Faces[next].LightmapOffset : bsp.Lighting.Length;
			int bytes = end - face.LightmapOffset;
			int styles = face.Style1 == 255 ? 1 : face.Style2 == 255 ? 2 : face.Style3 == 255 ? 3 : 4;
			if ( bytes > 0 && surface.Size.x * surface.Size.y * styles * 3 != bytes )
			{
				var precise = MeasureSurface( bsp, faceIndex, true );
				if ( precise.Size.x * precise.Size.y * styles * 3 == bytes ) surface = precise;
			}
			_surfaces[faceIndex] = surface;
		} );

		// A full 2048 page costs 48 MiB across the three channels. Fit small maps
		// to a smaller atlas, leaving space for packing gaps and the largest face.
		long area = 0;
		float largest = 0;
		foreach ( var surface in _surfaces )
		{
			area += (long)surface.Size.x * (long)surface.Size.y;
			largest = MathF.Max( largest, MathF.Max( surface.Size.x, surface.Size.y ) );
		}
		int size = 256;
		while ( size < 2048 && (size < largest || size * size < area * 1.25) ) size *= 2;
		_lightmapPageSize = size;

		var root = NewLightmapRoot( size );
		byte[] red = [], green = [], blue = [];
		var page = 0;

		void FinishPage()
		{
			if ( red.Length == 0 ) return;
			_lightmapPages.Add(
			[
				Texture.Create( size, size, ImageFormat.RGBA8888 ).WithData( red ).Finish(),
				Texture.Create( size, size, ImageFormat.RGBA8888 ).WithData( green ).Finish(),
				Texture.Create( size, size, ImageFormat.RGBA8888 ).WithData( blue ).Finish(),
			] );
		}

		for ( var faceIndex = 0; faceIndex < faceCount; ++faceIndex )
		{
			var face = bsp.Faces[faceIndex];

			// Sky, liquid and other special surfaces carry no samples, so don't waste atlas space.
			if ( face.LightmapOffset < 0 )
				continue;

			var width = (int)_surfaces[faceIndex].Size.x;
			var height = (int)_surfaces[faceIndex].Size.y;

			if ( width <= 0 || height <= 0 || width > size || height > size )
				throw new InvalidDataException( $"{FilePath}: face {faceIndex} has invalid lightmap dimensions {width}x{height}." );

			var node = AllocateLightmapRect( root, width, height );

			// Current page is full: finalise it and start a fresh one.
			if ( node is null )
			{
				FinishPage();
				page++;
				root = NewLightmapRoot( size );
				red = new byte[size * size * 4];
				green = new byte[size * size * 4];
				blue = new byte[size * size * 4];
				node = AllocateLightmapRect( root, width, height );
			}

			_surfaces[faceIndex].Page = page;

			if ( node is null )
				throw new InvalidDataException( $"{FilePath}: face {faceIndex} does not fit in an empty lightmap page." );

			_surfaces[faceIndex].Offset = new Vector2( node.X, node.Y );

			if ( red.Length == 0 )
			{
				red = new byte[size * size * 4];
				green = new byte[size * size * 4];
				blue = new byte[size * size * 4];
			}
			ReadOnlySpan<byte> styles = [face.Style0, face.Style1, face.Style2, face.Style3];
			var luxels = width * height;
			var block = 0;

			for ( var s = 0; s < styles.Length; ++s )
			{
				if ( styles[s] == 255 )
					break;
				if ( styles[s] >= LightStyles.StyleCount )
					throw new InvalidDataException( $"{FilePath}: face {faceIndex} has invalid lightstyle {styles[s]}." );

				int source = checked(face.LightmapOffset + block++ * luxels * 3);
				if ( source < 0 || source > bsp.Lighting.Length - luxels * 3 )
					throw new InvalidDataException( $"{FilePath}: face {faceIndex} has invalid lightmap samples." );
				for ( var y = 0; y < height; ++y )
				{
					int src = source + y * width * 3;
					int dst = (((node.Y + y) * size) + node.X) * 4 + s;
					for ( var x = 0; x < width; ++x, src += 3, dst += 4 )
					{
						red[dst] = bsp.Lighting[src + 0];
						green[dst] = bsp.Lighting[src + 1];
						blue[dst] = bsp.Lighting[src + 2];
					}
				}
			}
		}

		FinishPage();
	}

	private static FaceSurface MeasureSurface( BspFile bsp, int faceIndex, bool precise )
	{
		static float Project( Vector3 v, Vector3 axis, float offset, bool precise ) => precise
			? (float)((double)v.x * axis.x + (double)v.y * axis.y + (double)v.z * axis.z + offset)
			: Vector3.Dot( v, axis ) + offset;

		var face = bsp.Faces[faceIndex];
		var texInfo = bsp.TexInfos[face.TextureInfo];

		var umin = float.MaxValue;
		var vmin = float.MaxValue;
		var umax = float.MinValue;
		var vmax = float.MinValue;

		for ( var edge = 0; edge < face.EdgeCount; ++edge )
		{
			var vertex = bsp.VertexFromSurfEdge( face.FirstEdge + edge );

			var u = Project( vertex, texInfo.S, texInfo.OffsetS, precise );
			var v = Project( vertex, texInfo.T, texInfo.OffsetT, precise );

			umin = MathF.Min( u, umin );
			vmin = MathF.Min( v, vmin );
			umax = MathF.Max( u, umax );
			vmax = MathF.Max( v, vmax );
		}

		var minu = MathF.Floor( umin / LuxelSize );
		var maxu = MathF.Ceiling( umax / LuxelSize );
		var minv = MathF.Floor( vmin / LuxelSize );
		var maxv = MathF.Ceiling( vmax / LuxelSize );

		var width = (int)(maxu - minu + 1);
		var height = (int)(maxv - minv + 1);

		return new FaceSurface
		{
			UMin = minu * LuxelSize,
			VMin = minv * LuxelSize,
			Size = new Vector2( width, height ),
		};
	}

	/// <summary>
	/// Maps a face's texture space coordinate into its slot in the lightmap atlas, offsetting by
	/// half a luxel so we sample texel centres.
	/// </summary>
	private Vector2 LightmapCoord( FaceSurface surface, float u, float v )
	{
		return new Vector2(
			(u - surface.UMin + LuxelSize * 0.5f) / LuxelSize + surface.Offset.x,
			(v - surface.VMin + LuxelSize * 0.5f) / LuxelSize + surface.Offset.y ) / _lightmapPageSize;
	}

	private static LightmapNode NewLightmapRoot( int size ) => new( 0, 0, size, size );

	private sealed class LightmapNode( int x, int y, int width, int height )
	{
		public readonly int X = x;
		public readonly int Y = y;
		public readonly int Width = width;
		public readonly int Height = height;
		public LightmapNode Left;
		public LightmapNode Right;
		public int MaxW = width;
		public int MaxH = height;
	}

	private static LightmapNode AllocateLightmapRect( LightmapNode node, int width, int height )
	{
		if ( node.MaxW < width || node.MaxH < height )
			return null;

		if ( node.Left is not null )
		{
			var ret = AllocateLightmapRect( node.Left, width, height )
				?? AllocateLightmapRect( node.Right, width, height );

			node.MaxW = Math.Max( node.Left.MaxW, node.Right.MaxW );
			node.MaxH = Math.Max( node.Left.MaxH, node.Right.MaxH );
			return ret;
		}

		if ( node.Width < width || node.Height < height ) return null;

		if ( node.Width == width && node.Height == height )
		{
			node.MaxW = 0;
			node.MaxH = 0;
			return node;
		}

		if ( (node.Width - width) > (node.Height - height) )
		{
			node.Left = new( node.X, node.Y, width, node.Height );
			node.Right = new( node.X + width, node.Y, node.Width - width, node.Height );
		}
		else
		{
			node.Left = new( node.X, node.Y, node.Width, height );
			node.Right = new( node.X, node.Y + height, node.Width, node.Height - height );
		}

		var result = AllocateLightmapRect( node.Left, width, height );

		node.MaxW = Math.Max( node.Left.MaxW, node.Right.MaxW );
		node.MaxH = Math.Max( node.Left.MaxH, node.Right.MaxH );
		return result;
	}
}
