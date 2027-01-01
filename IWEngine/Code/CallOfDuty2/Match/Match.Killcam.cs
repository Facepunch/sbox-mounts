using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty2;

// Whoever was killed gets to see it through the eyes of the killer, like in the game's own scripts
public sealed partial class Match
{
	[Title( "Killcam" ), Group( "Call of Duty 2" ), Order( -5 )]
	[ConVar( "cod2.killcam", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, show players how they were killed through the eyes of whoever did it. The use key skips it." )]
	public static bool HasKillcam { get; set; } = true;

	const float BarHigh = 112, TitleSize = 34, ArrowSize = 20;

	/// <param name="killer">The object of whoever did it, as that can be gone already.</param>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowKiller( PlayerController player, Guid killer )
	{
		if ( player.IsValid() && !player.IsProxy ) Replay.Current?.Begin( player.GameObject.Id, killer );
	}

	/// <summary>Whether the key to skip the replay is down.</summary>
	internal bool WantsToSkip => !IsMenuOpen && !IsInLobby && (Input.Down( "use" ) || HasKeys && Input.Down( UseKey ));

	void DrawKillcam( Painter hud, GameMount mount, Replay replay )
	{
		if ( replay.View is ReplayView view )
		{
			var middle = Screen.Size / 2;
			if ( view.InScope ) Gun.DrawScope( hud, view.Gun );
			else if ( !view.IsAimed ) Crosshair.Draw( Mount, hud, middle, view.Gun.Reticle, view.Gun.Weapon.StandSpread, Scene.Camera );
		}
		// Seen through walls, like in the game
		if ( replay.VictimAt is { } victim && victim + Vector3.Up * 88 is var above && Vector3.Dot( above - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) > 10 )
		{
			var spot = Scene.Camera.PointToScreenPixels( above );
			float size = ArrowSize * Unit;
			Picture( hud, "headiconyouinkillcam", new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White );
		}
		float x = Screen.Width / 2, high = BarHigh * Unit;
		Shade( hud, new Rect( 0, 0, Screen.Width, high ), Color.Black.WithAlpha( 0.5f ) );
		Shade( hud, new Rect( 0, Screen.Height - high, Screen.Width, high ), Color.Black.WithAlpha( 0.5f ) );
		Write( hud, mount, Words( "MP_KILLCAM", "KILLCAM" ), x, 40 * Unit, TitleSize * Unit, Color.White, 0.5f );
		var key = Input.GetButtonOrigin( HasKeys ? UseKey : "use" )?.ToUpperInvariant() ?? "E";
		Write( hud, mount, Words( "PLATFORM_PRESS_TO_RESPAWN", "Press [{+activate}] to respawn" ).Replace( "USE [[{+activate}]]", "[{+activate}]" ).Replace( "[{+activate}]", key ), x, 78 * Unit, 14 * Unit, Color.White, 0.5f );
		Write( hud, mount, replay.Left.ToString( "0.0", System.Globalization.CultureInfo.InvariantCulture ), x, 420 * Unit, TitleSize * Unit, Color.White, 0.5f );
	}
}
