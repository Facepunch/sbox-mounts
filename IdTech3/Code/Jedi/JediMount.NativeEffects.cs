namespace IdTech3.jedi;

public abstract partial class JediMount
{
	private readonly Dictionary<string, Sprite> nativeSprites = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, Material> nativeLineMaterials = new( StringComparer.OrdinalIgnoreCase );
	internal Sprite NativeEffectSprite( string shader )
	{
		if ( nativeSprites.TryGetValue( shader, out var cached ) )
			return cached;
		var source = LoadEffectSprite( shader );
		if ( source == null )
			return null;
		if ( DescribeMaterial( shader ).Blend != 2 )
			return nativeSprites[shader] = source;
		// Q3 ONE/ONE effects ignore texture alpha, which is frequently zero in the original TGA.
		// Native sprite/line shaders use SRC_ALPHA/ONE, so preserve RGB and supply opaque alpha.
		var textures = source.Animations[0].Frames.Select( frame =>
		{
			using var image = frame.Texture.GetBitmap();
			var pixels = image.GetPixels();
			for ( int i = 0; i < pixels.Length; i++ )
				pixels[i] = pixels[i].WithAlpha( 1 );
			image.SetPixels( pixels );
			return image.ToTexture();
		} ).ToArray();
		var sprite = Sprite.FromTextures( textures, source.Animations[0].FrameRate );
		sprite.Animations[0].LoopMode = Sprite.LoopMode.None;
		return nativeSprites[shader] = sprite;
	}
	internal Material NativeLineMaterial( string shader )
	{
		if ( nativeLineMaterials.TryGetValue( shader, out var cached ) )
			return cached;
		var material = (effectLineShader != null ? Material.FromShader( effectLineShader ) : Material.Load( "materials/default/default_line.vmat" )).CreateCopy( "jediacademy/line/" + shader );
		material.Set( "g_tColor", NativeEffectSprite( shader )?.Animations[0].Frames[0].Texture ?? Texture.White );
		return nativeLineMaterials[shader] = material;
	}
}
