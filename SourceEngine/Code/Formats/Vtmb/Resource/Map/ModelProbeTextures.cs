using System;

namespace Source1.Vtmb;

/// <summary>
/// One leaf's probes in the native light probe layout: six ambient cube layers, then four direct-light indices and
/// four square-rooted strengths per probe. Ported from the SourceEngine mount's <c>BspProbeTextureData</c>.
/// </summary>
internal sealed class ModelProbeData
{
	// The native layers run +X, +Y, +Z, -X, -Y, -Z; Source cubes run +X, -X, +Y, -Y, +Z, -Z.
	private static readonly int[] NativeSides = [0, 2, 4, 1, 3, 5];
	public byte[] Data { get; }
	public Vector3Int Counts { get; }
	private readonly int _probes;

	public ModelProbeData( Vector3Int counts )
	{
		Counts = counts;
		_probes = counts.x * counts.y * counts.z;
		Data = new byte[_probes * 60];
		Data.AsSpan( _probes * 48, _probes * 4 ).Fill( 255 );
	}

	public void Write( int probe, ReadOnlySpan<Vector3> cube, ReadOnlySpan<int> indices, ReadOnlySpan<float> strengths )
	{
		for ( int layer = 0; layer < 6; layer++ )
		{
			var color = cube[NativeSides[layer]];
			int offset = (layer * _probes + probe) * 8;
			WriteHalf( offset, color.x );
			WriteHalf( offset + 2, color.y );
			WriteHalf( offset + 4, color.z );
			WriteHalf( offset + 6, 1 );
		}

		for ( int channel = 0; channel < 4; channel++ )
		{
			int index = indices[channel];
			Data[_probes * 48 + probe * 4 + channel] = index < 0 ? (byte)255 : (byte)index;
			WriteHalf( _probes * 52 + probe * 8 + channel * 2, index < 0 ? 0 : MathF.Sqrt( Math.Max( 0, strengths[channel] ) ) );
		}
	}

	private void WriteHalf( int offset, float value )
	{
		value = float.IsNaN( value ) ? 0 : Math.Clamp( value, 0, 65504 );
		BitConverter.TryWriteBytes( Data.AsSpan( offset, 2 ), (Half)value );
	}
}

/// <summary>
/// Packs leaves with matching XY probe counts into shared volume textures, giving each volume its Z slice of the atlas.
/// Ported from the SourceEngine mount's <c>BspProbeTextures</c>.
/// </summary>
internal sealed class ModelProbeTextures( string resourcePrefix ) : IDisposable
{
	private const int MaxDepth = 2048;
	private readonly record struct Leaf( LightProbeVolume Volume, int Depth, byte[] Data );

	private sealed class Page
	{
		public readonly List<Leaf> Leaves = [];
		public int Depth;
	}

	private readonly Dictionary<(int Width, int Height), Page> _pages = [];
	private readonly List<Texture> _textures = [];

	public void Add( LightProbeVolume volume, ModelProbeData data )
	{
		var counts = data.Counts;
		var size = (counts.x, counts.y);
		if ( !_pages.TryGetValue( size, out var page ) )
			_pages.Add( size, page = new Page() );
		if ( (page.Depth + counts.z) * 6 > MaxDepth )
			Upload( counts.x, counts.y, page );
		page.Leaves.Add( new Leaf( volume, counts.z, data.Data ) );
		page.Depth += counts.z;
	}

	public void Finish()
	{
		foreach ( var ((width, height), page) in _pages )
			Upload( width, height, page );
		_pages.Clear();
	}

	private void Upload( int width, int height, Page page )
	{
		if ( page.Leaves.Count == 0 )
			return;
		int probes = width * height * page.Depth;
		var ambient = new byte[probes * 48];
		var indices = new byte[probes * 4];
		var scalars = new byte[probes * 8];
		int offset = 0;
		foreach ( var leaf in page.Leaves )
		{
			int count = width * height * leaf.Depth;
			leaf.Data.AsSpan( 0, count * 48 ).CopyTo( ambient.AsSpan( offset * 48 ) );
			leaf.Data.AsSpan( count * 48, count * 4 ).CopyTo( indices.AsSpan( offset * 4 ) );
			leaf.Data.AsSpan( count * 52 ).CopyTo( scalars.AsSpan( offset * 8 ) );
			offset += count;
		}

		var light = CreateTexture( width, height, page.Depth * 6, ImageFormat.RGBA16161616F, ambient );
		var lightIndices = CreateTexture( width, height, page.Depth, ImageFormat.RGBA8888, indices );
		var lightScalars = CreateTexture( width, height, page.Depth, ImageFormat.RGBA16161616F, scalars );
		int slice = 0;
		foreach ( var leaf in page.Leaves )
		{
			leaf.Volume.Texture = light;
			leaf.Volume.IndicesTexture = lightIndices;
			leaf.Volume.ScalarsTexture = lightScalars;
			leaf.Volume.AtlasZOffset = (float)slice / page.Depth;
			leaf.Volume.AtlasZScale = (float)leaf.Depth / page.Depth;
			slice += leaf.Depth;
		}

		page.Leaves.Clear();
		page.Depth = 0;
	}

	private Texture CreateTexture( int width, int height, int depth, ImageFormat format, byte[] data )
	{
		var texture = Texture.CreateVolume( width, height, depth, format )
			.WithName( $"{resourcePrefix}/probes/atlas_{_textures.Count}" ).WithStaticUsage().WithData( data ).Finish();
		if ( texture is null || !texture.IsValid || texture.IsError )
			throw new InvalidOperationException( $"{resourcePrefix}: could not create {width}x{height}x{depth} {format} probe atlas." );
		_textures.Add( texture );
		return texture;
	}

	public void Dispose()
	{
		foreach ( var texture in _textures )
			texture.Dispose();
		_textures.Clear();
		_pages.Clear();
	}
}
