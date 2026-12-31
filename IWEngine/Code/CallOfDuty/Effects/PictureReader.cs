using System.Text.RegularExpressions;
using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>Reads the pictures and models that effects are made of. The effects themselves say which of them give off light, which the end of a name tells here.</summary>
sealed class PictureReader( GameMount host ) : EffectPictures( host )
{
	public override float LightPower => 4;

	/// <summary>The game's settings for some of these are in a file that didn't come with it.</summary>
	static string[] FilesOf( string name ) => [name, Regex.Replace( name, @"/sn/(\w+?)_?sn_?(stage)?(\d)$", "/$1_stage$3" ), Regex.Replace( name, "(_sn|_alph)$", "" ), Regex.Replace( name, "_m$", "a" ), "gfx/effects/fire/fire_wisp1"];

	protected override EffectPicture Make( string name )
	{
		bool glows = name.EndsWith( Glow );
		var picture = new EffectPicture { Glows = glows };
		_ = Load( glows ? name[..^Glow.Length] : name, picture );
		return picture;
	}

	async Task Load( string name, EffectPicture picture )
	{
		Pixels? pixels = null;
		byte[] data = null;
		await GameTask.RunInThreadAsync( () =>
		{
			pixels = FilesOf( name ).Select( host.ReadPicture ).FirstOrDefault( x => x is not null );
			if ( pixels is not { } read ) return;
			data = TextureDecoder.ToRgba( read );
			if ( !picture.Glows ) return;
			// What adds light doesn't care for this
			for ( int i = 3; i < data.Length; i += 4 ) data[i] = 255;
		} );
		await GameTask.MainThread();
		if ( pixels is not { } found || !host.IsMounted ) return;
		var key = $"cod1_{name}{(picture.Glows ? "_glow" : "")}";
		picture.Fill( key, Texture.Create( found.Width, found.Height ).WithName( key ).WithData<byte>( data ).WithMips().Finish() );
	}

	protected override string ModelOf( string name ) => name.StartsWith( "xmodel/", StringComparison.OrdinalIgnoreCase ) ? name["xmodel/".Length..] : name;

	static bool Covers( EffectPart part ) => part.Flags.Contains( "useAlpha" ) || FileParticle.ShapeOf( part ) == EffectShape.Mark;

	protected override (IEnumerable<string>, IEnumerable<string>, IEnumerable<string>) PartsOf( string effect )
	{
		var parts = host.ReadEffect( effect ) ?? [];
		return (parts.SelectMany( x => x.Pictures.Select( y => Covers( x ) ? y : y + Glow ) ), parts.SelectMany( x => x.Models ), parts.SelectMany( x => x.Plays.Concat( x.Trails ).Concat( x.Impacts ).Concat( x.Ends ) ));
	}
}
