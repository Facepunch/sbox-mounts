using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// Whoever was killed gets to see it through the eyes of the killer, like in the game's own scripts
public sealed partial class Match
{
	[Title( "Killcam" ), Group( "Modern Warfare 2" ), Order( -5 )]
	[ConVar( "mw2.killcam", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, show players how they were killed through the eyes of whoever did it. The use key skips it." )]
	public static bool HasKillcam { get; set; } = true;

	const float BarHigh = 69, CamTitleSize = 30, ArrowSize = 20;
	/// <summary>Whose eyes those are.</summary>
	Guid _killer;

	/// <param name="killer">The object of whoever did it, as that can be gone already.</param>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowKiller( PlayerController player, Guid killer, Guid who )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		if ( Current is { } match ) match._killer = who;
		Replay.Current?.Begin( player.GameObject.Id, killer );
	}

	/// <summary>Whether the key to skip the replay is down.</summary>
	internal bool WantsToSkip => !IsMenuOpen && !IsInLobby && (Input.Down( "use" ) || HasKeys && Input.Down( UseKey ));

	void DrawKillcam( Painter hud, GameMount mount, Replay replay )
	{
		if ( replay.View is ReplayView view )
		{
			var middle = Screen.Size / 2;
			if ( view.InScope ) Gun.DrawScope( hud, view.Gun );
			else if ( !view.IsAimed ) Crosshair.Draw( Mount, hud, middle, view.Gun.Reticle, view.Gun.Weapon.HipSpreadMin, Scene.Camera );
		}
		// Seen through walls, like in the game
		if ( replay.VictimAt is { } victim && victim + Vector3.Up * 88 is var above && Vector3.Dot( above - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) > 10 )
		{
			var spot = Scene.Camera.PointToScreenPixels( above );
			float size = ArrowSize * Unit;
			Picture( hud, "headiconyouinkillcam", new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White );
		}
		float x = Screen.Width / 2, high = BarHigh * Unit;
		var red = new Color( 0.49f, 0.05f, 0.03f, 0.5f );
		Shade( hud, new Rect( 0, 0, Screen.Width, high ), red );
		Shade( hud, new Rect( 0, Screen.Height - high, Screen.Width, high ), red );
		WriteBig( hud, mount, Words( "MP_KILLCAM", "KILLCAM" ), x, 28 * Unit, CamTitleSize * Unit, Color.White, 0.5f );
		var key = Input.GetButtonOrigin( HasKeys ? UseKey : "use" )?.ToUpperInvariant() ?? "E";
		Write( hud, mount, $"Press {key} to skip", x, 56 * Unit, 14 * Unit, Color.White, 0.5f );
		if ( CanCopy ) Write( hud, mount, _copied ? Words( "PLATFORM_COPIED_CLASS", "Class copied" ) : $"Press [{key}] to copy this class", x, 404 * Unit, 14 * Unit, MenuGold, 0.5f );
		// Who it was, on their own card
		if ( Teams.ContainsKey( _killer ) ) DrawCard( hud, mount, _killer, NameOf( _killer ), Screen.Width / 2 - 104 * Unit, 421 * Unit, 1, 1, AreFoes( _killer, MyId ) ? MenuRed : AlliesColor );
		Write( hud, mount, replay.Left.ToString( "0.0", System.Globalization.CultureInfo.InvariantCulture ), Screen.Width - 40 * Unit, 446 * Unit, 20 * Unit, Color.White, 1 );
	}
}
