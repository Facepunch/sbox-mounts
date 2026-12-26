namespace EvolutionEngine.Formats;

internal enum AssetType
{
	StaticModel = 102,
	Sound = 139,
	TextureArray = 166,
	VolumeTexture = 174,
	Cubemap = 177,
	ReflectionProbe = 183,
	SkinnedModel = 281
}

/// <summary>What every entry of an H. package starts with.</summary>
internal readonly record struct AssetHeader( AssetType Type, string Attributes )
{
	public static AssetHeader Read( ref AssetReader reader )
	{
		reader.Skip( 16 ); // hash
		for ( int i = reader.Count( 4 ); i > 0; i-- ) reader.String(); // source files
		var attributes = reader.String();
		if ( attributes.Length > 0 ) reader.Skip( 1 );
		return new( (AssetType)(reader.Int32() & 0xFFFF), attributes );
	}
}
