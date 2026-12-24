using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A picture that the game shows on the screen.</summary>
sealed class HudPicture( ZoneMaterial material ) : ResourceLoader<GameMount>
{
	static string[] Names => [.. Perks.All.Select( Perks.Icon ), "specialty_instakill_zombies", "specialty_doublepoints_zombies", "scorebar_zom_1", "hud_dpad_blood", "hud_lui_dpad_circle", "overlay_low_health", "faction_tranzit", "faction_cdc", "hud_status_dead", "waypoint_revive_zm", "hud_zombie_afterlife_meter", "lui_leftshadow", "menu_button_backing_highlight", .. LobbyPlace.Pictures, .. Throwables.All.Select( Throwables.IconOf ), .. BuildKind.All.SelectMany( x => x.Parts ).Select( x => x.Icon ).Where( x => x is not null ).Distinct(), .. Enumerable.Range( 1, 4 ).Select( x => $"ping_bar_0{x}" ), .. Enumerable.Range( 1, 5 ).Select( x => $"hud_chalk_{x}" )];

	static string PathOf( string name ) => $"hud/{name}";
	public static string UrlOf( GameMount host, string name ) => $"mount://{host.Ident}/{PathOf( name )}.vtex";

	public static void Register( MountContext context, GameMount host )
	{
		foreach ( var name in Names )
			if ( host.FindMaterial( name ) is { } material ) context.Add( ResourceType.Texture, PathOf( name ), new HudPicture( material ) );
	}

	protected override object Load() => Host.Materials.LoadImage( material, Path );
}
