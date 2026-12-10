using System;
using System.IO;

namespace Source1.Vtmb;

partial class MapLoader
{
	private const int LightmapAtlasSize = 2048;
	private readonly List<LightmapAtlas> _lightmapPages = [];
	private Texture _fullbright;
	/// <summary>Faces of both passes (world and 3D skybox) whose lightmaps follow a light style.</summary>
	private readonly List<SourceLightStyles.StyledFace> _styledFaces = [];

	/// <summary>
	/// Packs each lit face's luxels into atlas pages. Lump 8 holds, per style, one <c>ColorRGBExp32</c> plane
	/// (four on bump-lit faces, the flat one first). Styles are summed at their starting brightness and the
	/// result is stored as Bloodlines' gamma-space lightmap texel. Faces lit by any style but 0 also keep their per-style
	/// luxels in <see cref="_styledFaces"/>, which <see cref="SourceLightStyles"/> sums again as the styles change.
	/// </summary>
	private FaceSurface[] BuildLightmaps( BspFile bsp )
	{
		var styled = new List<(int Page, SourceLightStyles.StyledFace Face)>();
		_lightmapPages.Clear();
		var patterns = BspGeometry.BuildLightstylePatterns( bsp );
		var surfaces = new FaceSurface[bsp.Faces.Length];
		var world = bsp.Models[0];
		for ( int i = 0; i < bsp.Faces.Length; i++ )
		{
			ref var face = ref bsp.Faces[i];
			var model = i >= world.FirstFace && i < world.FirstFace + world.FaceCount ? 0 : -1;
			if ( !InScene( bsp, i, model ) || !BspGeometry.IsRenderable( bsp, face ) || face.LightOffset == -1 )
				continue;
			int count = face.StyleCount;
			if ( count == 0 )
				continue;
			int width = face.LightmapSizeS + 1;
			int height = face.LightmapSizeT + 1;
			if ( width <= 0 || height <= 0 || width > LightmapAtlasSize || height > LightmapAtlasSize )
			{
				Warn( $"face {i} has invalid lightmap dimensions {width}x{height}" );
				continue;
			}

			int planes = (bsp.TexInfos[face.TexInfo].Flags & BspSurfaceFlags.BumpLight) != 0 ? 4 : 1;
			long planeBytes = (long)width * height * 4;
			if ( face.LightOffset + planeBytes * planes * count > bsp.LightingData.Length )
			{
				Warn( $"face {i} lightmap extends past the lighting lump" );
				continue;
			}

			LightmapNode node = null;
			int pageIndex = 0;
			for ( ; pageIndex < _lightmapPages.Count; pageIndex++ )
			{
				node = _lightmapPages[pageIndex].Allocate( width, height );
				if ( node is not null )
					break;
			}

			if ( node is null )
			{
				var atlas = new LightmapAtlas( LightmapAtlasSize );
				_lightmapPages.Add( atlas );
				node = atlas.Allocate( width, height ) ?? throw new InvalidDataException( $"Face {i} does not fit an empty lightmap atlas." );
			}

			surfaces[i] = new FaceSurface
			{
				OffsetX = node.X,
				OffsetY = node.Y,
				Width = width,
				Height = height,
				Page = pageIndex,
				StyleCount = count,
				Planes = planes,
				LightmapMinsS = face.LightmapMinsS,
				LightmapMinsT = face.LightmapMinsT
			};
		}

		foreach ( var atlas in _lightmapPages )
			atlas.FinalizePacking();

		Span<float> weights = stackalloc float[BspFace.MaxStyles];
		for ( int i = 0; i < surfaces.Length; i++ )
		{
			ref var surface = ref surfaces[i];
			if ( surface.Width == 0 )
				continue;
			ref var face = ref bsp.Faces[i];
			var atlas = _lightmapPages[surface.Page];
			surface.InverseAtlasSize = new Vector2( 1.0f / atlas.Width, 1.0f / atlas.Height );
			for ( int style = 0; style < surface.StyleCount; style++ )
			{
				var index = face.Style( style );
				weights[style] = index < LightmapCodec.StyleCount ? LightmapCodec.StyleValue( patterns[index], 0 ) : 1.0f;
			}

			int luxels = surface.Width * surface.Height;
			int planeBytes = luxels * 4;
			var samples = bsp.LightingData.AsSpan( face.LightOffset, planeBytes * surface.Planes * surface.StyleCount );
			if ( surface.StyleCount > 1 || face.Style( 0 ) != 0 )
			{
				var styles = new byte[surface.StyleCount];
				var flat = new byte[planeBytes * surface.StyleCount];
				for ( int style = 0; style < surface.StyleCount; style++ )
				{
					styles[style] = face.Style( style );
					samples.Slice( style * surface.Planes * planeBytes, planeBytes ).CopyTo( flat.AsSpan( style * planeBytes ) );
				}

				styled.Add( (surface.Page, new( null, surface.OffsetX, surface.OffsetY, surface.Width, surface.Height, styles, flat )) );
			}

			for ( int y = 0; y < surface.Height; y++ )
			{
				for ( int x = 0; x < surface.Width; x++ )
				{
					int luxel = x + y * surface.Width;
					var color = Vector3.Zero;
					for ( int style = 0; style < surface.StyleCount; style++ )
						if ( weights[style] > 0 )
							color += LightmapCodec.Decode( samples.Slice( style * surface.Planes * planeBytes + luxel * 4, 4 ) ) * weights[style];
					int to = ((surface.OffsetY + y) * atlas.Width + surface.OffsetX + x) * 4;
					atlas.Data[to] = LightmapCodec.ToTexel( color.x );
					atlas.Data[to + 1] = LightmapCodec.ToTexel( color.y );
					atlas.Data[to + 2] = LightmapCodec.ToTexel( color.z );
					atlas.Data[to + 3] = 255;
				}
			}
		}

		for ( int page = 0; page < _lightmapPages.Count; page++ )
			_lightmapPages[page].Upload( $"{ResourcePrefix}/lightmaps/{page}" );
		foreach ( var (page, face) in styled )
			_styledFaces.Add( face with { Page = _lightmapPages[page].Texture } );
		return surfaces;
	}

	private Texture GetLightmap( int page )
	{
		if ( page >= 0 )
			return _lightmapPages[page].Texture;
		// Faces without baked light draw at full brightness: a texel of 0.5 doubles to 1.
		return _fullbright ??= Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithName( $"{ResourcePrefix}/lightmaps/fullbright" )
			.WithData( new byte[] { 128, 128, 128, 255 } ).Finish();
	}

	private struct FaceSurface
	{
		public int OffsetX, OffsetY, Width, Height, Page, StyleCount, Planes;
		public int LightmapMinsS, LightmapMinsT;
		public Vector2 InverseAtlasSize;
		public readonly bool HasLightmap => Width > 0 && Height > 0;
	}

	private sealed class LightmapAtlas( int size )
	{
		private readonly LightmapNode root = new( 0, 0, size, size );
		private int occupiedWidth, occupiedHeight;
		public int Width { get; private set; }
		public int Height { get; private set; }
		public byte[] Data { get; private set; }
		public Texture Texture { get; private set; }

		public LightmapNode Allocate( int width, int height )
		{
			var node = AllocateRect( root, width, height );
			if ( node is not null )
			{
				occupiedWidth = Math.Max( occupiedWidth, node.X + width );
				occupiedHeight = Math.Max( occupiedHeight, node.Y + height );
			}
			return node;
		}

		public void FinalizePacking()
		{
			Width = (int)System.Numerics.BitOperations.RoundUpToPowerOf2( (uint)occupiedWidth );
			Height = (int)System.Numerics.BitOperations.RoundUpToPowerOf2( (uint)occupiedHeight );
			Data = new byte[Width * Height * 4];
		}

		public void Upload( string name )
		{
			Texture = Texture.Create( Width, Height, ImageFormat.RGBA8888 ).WithName( name ).WithData( Data ).Finish();
			Data = null;
		}

		private static LightmapNode AllocateRect( LightmapNode node, int w, int h )
		{
			if ( node.FreeWidth < w || node.FreeHeight < h )
				return null;
			if ( node.First is null )
			{
				if ( node.Width == w && node.Height == h )
				{
					node.FreeWidth = node.FreeHeight = 0;
					return node;
				}

				if ( (node.Width - w) > (node.Height - h) )
				{
					node.First = new LightmapNode( node.X, node.Y, w, node.Height );
					node.Second = new LightmapNode( node.X + w, node.Y, node.Width - w, node.Height );
				}
				else
				{
					node.First = new LightmapNode( node.X, node.Y, node.Width, h );
					node.Second = new LightmapNode( node.X, node.Y + h, node.Width, node.Height - h );
				}
			}

			var result = AllocateRect( node.First, w, h ) ?? AllocateRect( node.Second, w, h );
			node.FreeWidth = Math.Max( node.First.FreeWidth, node.Second.FreeWidth );
			node.FreeHeight = Math.Max( node.First.FreeHeight, node.Second.FreeHeight );
			return result;
		}
	}

	private sealed class LightmapNode( int x, int y, int width, int height )
	{
		public readonly int X = x, Y = y, Width = width, Height = height;
		public int FreeWidth = width, FreeHeight = height;
		public LightmapNode First, Second;
	}
}
