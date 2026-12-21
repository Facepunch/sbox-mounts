namespace Unity;

/// <summary>Decal projectors' parts, each a decal resource of its own, and the pixels they're cut from.</summary>
partial class GameMount
{
	readonly Dictionary<DecalPart, DecalPartLoader> decalParts = [];
	readonly Dictionary<(ObjectRef Texture, int Mip), (Color32[] Pixels, int Width, int Height)> decalImages = [];

	void AddDecalPart( MountContext context, ObjectRef projector, Dictionary<ObjectRef, MaterialData> materials )
	{
		var data = DecalData.Read( ScriptData.Read( projector ).Fields );
		if ( data.Material.Class != ClassId.Material ) return;
		if ( !materials.TryGetValue( data.Material, out var material ) ) materials[data.Material] = material = new( data.Material.Open() );
		if ( DecalPart.Of( data.Material, material, data ) is not { } part || decalParts.ContainsKey( part ) ) return;
		var loader = new DecalPartLoader( part );
		context.Add( ResourceType.GameResource, $"decals/{SafeName( data.Material.Name )}_{decalParts.Count}.decal", loader );
		decalParts[part] = loader;
	}

	/// <summary>The decal for a part, made at once through the resource library, which gives it the path saved scenes use.</summary>
	internal DecalDefinition LoadDecal( DecalPart part )
	{
		if ( decalParts.GetValueOrDefault( part ) is not { } loader ) return null;
		var task = ResourceLibrary.LoadAsync<DecalDefinition>( loader.Path );
		return task.IsCompletedSuccessfully ? task.Result : null;
	}

	/// <summary>A texture's pixels at a mip, read back once for all the decal parts cut from it.</summary>
	internal (Color32[] Pixels, int Width, int Height) DecalImage( ObjectRef asset, int mip, Texture texture )
	{
		if ( decalImages.TryGetValue( (asset, mip), out var image ) ) return image;
		int width = Math.Max( texture.Width >> mip, 1 ), height = Math.Max( texture.Height >> mip, 1 );
		// The engine can't read BC7 back, so its blocks are decoded from the game's file.
		Color32[] pixels;
		if ( texture.ImageFormat == ImageFormat.BC7 )
		{
			var data = new TextureData( Data, asset );
			int offset = 0;
			for ( int i = 0; i < mip; i++ ) offset += data.MipSize( i );
			pixels = Bc7.Decode( data.Pixels.AsSpan( Math.Min( offset, data.Pixels.Length ) ), width, height );
		}
		else pixels = texture.GetPixels( mip );
		return decalImages[(asset, mip)] = (pixels, width, height);
	}

	internal void ReleaseDecalImages() => decalImages.Clear();
}
