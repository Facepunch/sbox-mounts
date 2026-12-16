namespace Unity;

internal sealed class TextureLoader( ObjectRef asset ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = new TextureData( Host.Data, asset );
		var pixels = SmallestFirst( data );
		return data.Faces == 6
			? Texture.CreateCube( data.Width, data.Height, data.Format ).WithName( Path ).WithMips( data.Mips ).WithStaticUsage().WithData( pixels ).Finish()
			: Texture.Create( data.Width, data.Height, data.Format ).WithName( Path ).WithMips( data.Mips ).WithStaticUsage().WithData( pixels ).Finish();
	}

	/// <summary>Unity stores the mips of each face in turn, from large to small. s&amp;box wants every face of a mip together, from small to large.</summary>
	static byte[] SmallestFirst( TextureData data )
	{
		var sizes = Enumerable.Range( 0, data.Mips ).Select( data.MipSize ).ToArray();
		int face = sizes.Sum();
		var result = new byte[face * data.Faces];
		int position = 0;
		for ( int mip = data.Mips - 1; mip >= 0; mip-- )
			for ( int i = 0; i < data.Faces; i++, position += sizes[mip] )
				data.Pixels.AsSpan( i * face + sizes.Take( mip ).Sum(), sizes[mip] ).CopyTo( result.AsSpan( position ) );
		return result;
	}
}
