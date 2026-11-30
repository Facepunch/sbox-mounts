namespace DungeonKeeper2;

/// <summary>A texture from the engine texture cache.</summary>
sealed class TextureLoader( string name ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		if ( Host.DecodeTexture( name ) is not { } image )
			return null;

		return Texture.Create( image.Width, image.Height )
			.WithName( Path )
			.WithData( image.Rgba )
			.WithMips()
			.Finish();
	}
}

/// <summary>A plain, opaque surface of one of the cache's textures.</summary>
sealed class MaterialLoader( string texture ) : ResourceLoader<GameMount>
{
	protected override object Load() => Host.GetMaterial( texture, KmfMaterialFlags.None );
}
