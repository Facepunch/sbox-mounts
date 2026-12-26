using WorldAtWar.Formats;

namespace WorldAtWar;

/// <summary>A picture that the game shows on the screen.</summary>
sealed class HudPicture( ZoneMaterial material ) : ResourceLoader<GameMount>
{
	static string[] Names => [.. Perks.All.Select( Perks.Icon ), "specialty_instakill_zombies", "specialty_doublepoints_zombies", "zombie_stopwatch", "zombie_stopwatchneedle", "zombie_stopwatch_glass", "scorebar_zom_1", "hud_status_dead", "overlay_low_health", "hit_direction", "menu_white_line_faded", "menu_button_backing_right", "menu_button_backing_highlight_right", .. Enumerable.Range( 1, 4 ).Select( x => $"scorebar_zom_long_{x}" ), .. Enumerable.Range( 1, 5 ).Select( x => $"hud_chalk_{x}" )];

	static string PathOf( string name ) => $"hud/{name}";
	public static string UrlOf( GameMount host, string name ) => $"mount://{host.Ident}/{PathOf( name )}.vtex";

	public static void Register( MountContext context, GameMount host )
	{
		foreach ( var name in Names )
			if ( host.FindMaterial( name ) is { } material ) context.Add( ResourceType.Texture, PathOf( name ), new HudPicture( material ) );
		foreach ( var name in ZombiesMode.LobbyPictures.Distinct() ) context.Add( ResourceType.Texture, PathOf( name ), new HudPicture( FromFile( name ) ) );
	}

	/// <summary>Pictures of the menus belong to zones that aren't read, but they are files of their own as well.</summary>
	static ZoneMaterial FromFile( string name ) => new() { Name = name, Textures = [new( 0, 0, new ZoneImage { Name = $",{name}" } )] };

	protected override object Load() => Host.Materials.LoadImage( material, Path );
}
