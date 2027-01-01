using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>Reads the pictures and models that effects are made of.</summary>
sealed class PictureReader( GameMount host ) : EffectPictures( host )
{
	public override float LightPower => 1.5f;

	protected override EffectPicture Make( string name )
	{
		var look = host.LookOf( name );
		var picture = new EffectPicture { Glows = look.Blending == Blending.Add, Columns = look.Columns, Rows = look.Rows };
		_ = Load( name, look, picture );
		return picture;
	}

	async Task Load( string name, SurfaceLook look, EffectPicture picture )
	{
		Pixels? pixels = null;
		byte[] data = null;
		await GameTask.RunInThreadAsync( () =>
		{
			pixels = host.ReadPicture( name );
			if ( pixels is not { } read ) return;
			data = TextureDecoder.ToRgba( read );
			if ( look.Blending == Blending.Darken ) MaterialCache.Darken( data );
			if ( !picture.Glows ) return;
			// What adds light doesn't care for this
			for ( int i = 3; i < data.Length; i += 4 ) data[i] = 255;
		} );
		await GameTask.MainThread();
		if ( pixels is not { } found || !host.IsMounted ) return;
		var key = $"cod2_{name}{(picture.Glows ? "_glow" : "")}";
		picture.Fill( key, Texture.Create( found.Width, found.Height ).WithName( key ).WithData<byte>( data ).WithMips().Finish() );
	}

	protected override string ModelOf( string name ) => name.StartsWith( "xmodel/", StringComparison.OrdinalIgnoreCase ) ? name["xmodel/".Length..] : name;

	protected override (IEnumerable<string>, IEnumerable<string>, IEnumerable<string>) PartsOf( string effect )
	{
		var parts = host.ReadEffect( effect ) ?? [];
		return (parts.SelectMany( x => x.Pictures ), parts.SelectMany( x => x.Models ), parts.SelectMany( x => x.Plays.Concat( x.Trails ).Concat( x.Impacts ).Concat( x.Ends ) ));
	}
}
