namespace IWEngine.ModernWarfare2;

/// <summary>Pictures of the game for the screen, by their names.</summary>
static class HudPicture
{
	/// <summary>Null when the installation doesn't have it.</summary>
	public static Texture Load( string name ) => IWMount.Of( GameMount.Id )?.Icons.Load( name );
}
