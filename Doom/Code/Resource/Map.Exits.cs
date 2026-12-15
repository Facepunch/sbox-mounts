using System;
using Doom.Wad;

namespace Doom;

partial class MapLoader
{
	private void BuildEnding()
	{
		BuildEnding( false );
		BuildEnding( true );
	}

	private void BuildEnding( bool secret )
	{
		var info = Wads.Info( Map.Name );
		var destination = ExitDestination( secret );
		if ( secret && destination is null ) return;
		var finale = info?.Ending;
		bool cast = finale is MapEnding.Cast || (finale is null && Map.Name == "MAP30");
		bool scroll = finale is MapEnding.Bunny || (finale is null && Map.Name == "E3M8");
		var picture = finale is MapEnding.Picture art ? art.Name : cast ? "BOSSBACK" : scroll ? "PFUB1" : Map.Name switch
		{
			"E1M8" => Wads.Wads[^1].Maps.Get( "E4M1" ) is null ? "HELP2" : "CREDIT",
			"E2M8" => "VICTORY2", "E4M8" => "ENDPIC", _ => finale is null ? null : "CREDIT"
		};
		string commercial = Wads.Wads[^1].CampaignName switch { "tnt" => "T", "plutonia" => "P", _ => "C" };
		var (key, backdrop) = (Map.Name, secret) switch
		{
			("E1M8", false) => ("E1TEXT", "FLOOR4_8"), ("E2M8", false) => ("E2TEXT", "SFLR6_1"),
			("E3M8", false) => ("E3TEXT", "MFLR8_4"), ("E4M8", false) => ("E4TEXT", "MFLR8_3"),
			("MAP30", false) => (commercial + "4TEXT", "RROCK17"),
			("MAP06", false) => (commercial + "1TEXT", "SLIME16"), ("MAP11", false) => (commercial + "2TEXT", "RROCK14"),
			("MAP20", false) => (commercial + "3TEXT", "RROCK07"), ("MAP15", true) => (commercial + "5TEXT", "RROCK13"),
			("MAP31", true) => (commercial + "6TEXT", "RROCK19"), _ => (null, "FLOOR4_6")
		};
		var story = (secret ? info?.InterTextSecret : info?.InterText) ?? (key is null ? null : Wads.Patch.FinaleTexts.GetValueOrDefault( key ) ?? Host.FinaleText( key ));
		if ( destination is not null )
		{
			if ( string.IsNullOrWhiteSpace( story ) ) return;
			picture = null;
			cast = scroll = false;
		}
		else if ( picture is null || Wads.FindPatch( picture ) is null ) return;
		var go = new GameObject( Root, true, "Episode ending" ) { NetworkMode = NetworkMode.Object };
		var ending = go.AddComponent<EpisodeEnding>();
		ending.Secret = secret;
		ending.Destination = destination;
		ending.Story = story;
		ending.ArtworkDirectory = Host.Url( $"{WadName}/endings" );
		if ( picture is not null ) ending.PicturePath = Host.Url( GameMount.EndPicturePath( WadName, picture ), "vtex" );
		ending.Scroll = scroll;
		if ( ending.Scroll ) ending.TitleSound = LoadSound( "DSPISTOL" );
		if ( cast )
		{
			ending.Cast = BuildCast();
			ending.Music = Host.MusicRecording( Wads, "D_EVIL" );
		}
		else if ( ending.Scroll ) ending.Music = Host.MusicRecording( Wads, "D_BUNNY" );
		if ( !string.IsNullOrWhiteSpace( ending.Story ) )
		{
			backdrop = info?.InterBackdrop ?? backdrop;
			if ( Wads.FindFlat( backdrop, out _ ) is not null || Wads.FindPatch( backdrop ) is not null )
				ending.BackdropPath = Host.Url( $"{WadName}/backdrops/{GameMount.ResourceName( backdrop )}", "vtex" );
			ending.StoryMusic = Host.MusicRecording( Wads, info?.InterMusic ?? (Map.Name.StartsWith( "MAP" ) ? "D_READ_M" : "D_VICTOR") );
		}
		if ( ending.Music is not null || ending.StoryMusic is not null ) Root.GetOrAddComponent<MapMusic>();
	}

	private string ExitDestination( bool secret ) =>
		Wads.NextMap( Map.Name, secret ) is { } next && Wads.FindMap( next ) is not null ? Host.Url( GameMount.MapPath( WadName, next ), "scene" ) : null;
}
