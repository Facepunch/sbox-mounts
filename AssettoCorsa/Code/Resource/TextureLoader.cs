using System;

namespace AssettoCorsa;

/// <summary>A texture embedded in a kn5 file, decoded on demand.</summary>
public sealed class TextureLoader( string kn5Rel, Name texName, bool normalSwizzle = false, float preserveAlphaRef = -1f, bool allowMips = false ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var kn5 = GameMount.OpenKn5( Host.FileSystem, kn5Rel );
		var entry = kn5.FindTexture( texName );
		if ( entry is null ) return null;
		using var stream = Host.FileSystem.OpenRead( kn5Rel );
		return TextureDecode.FromStream( stream, entry.Offset, entry.Size, $"{kn5Rel}:{texName.Text}", normalSwizzle, preserveAlphaRef, allowMips );
	}
}

/// <summary>A loose image file (skin override or loose next to the kn5).</summary>
public sealed class LooseTextureLoader( string imageRel, bool normalSwizzle = false, float preserveAlphaRef = -1f, bool allowMips = false ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var stream = Host.FileSystem.OpenRead( imageRel );
		return TextureDecode.FromStream( stream, 0, stream.Length, imageRel, normalSwizzle, preserveAlphaRef, allowMips );
	}
}
