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

	private string ExitDestination( bool secret )
	{
		var current = Map.Name;
		var info = Wads.Info( current );
		string next = secret ? info?.NextSecret : info?.Next;
		if ( next is null && info?.Ending is not null ) return null;
		next ??= DefaultDestination( current, secret );
		if ( next is null || !Wads.Wads.Any( wad => wad.Maps.Get( next ) is not null ) )
			return null;
		return Host.Url( GameMount.MapPath( WadName, next ), "scene" );
	}

	private static string DefaultDestination( string current, bool secret )
	{
		if ( current.Length == 5 && current.StartsWith( "MAP", StringComparison.Ordinal )
			&& int.TryParse( current.AsSpan( 3 ), out var number ) )
		{
			int target = (number, secret) switch
			{
				(15, true) => 31,
				(31, true) => 32,
				(31 or 32, false) => 16,
				(>= 1 and < 30, false) => number + 1,
				_ => 0
			};
			if ( target != 0 ) return $"MAP{target:00}";
		}
		else if ( current is ['E', >= '1' and <= '4', 'M', >= '1' and <= '9'] )
		{
			int target = (current[3], secret) switch
			{
				(_, true) => 9,
				('9', false) => current[1] switch { '1' => 4, '2' => 6, '3' => 7, _ => 3 },
				(< '8', false) => current[3] - '0' + 1,
				_ => 0
			};
			if ( target != 0 ) return $"E{current[1]}M{target}";
		}

		return null;
	}
}
