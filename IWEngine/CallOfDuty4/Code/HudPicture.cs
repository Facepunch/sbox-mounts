namespace ModernWarfare;

/// <summary>Pictures of the game for the screen, read when they are first needed.</summary>
static class HudPicture
{
	static readonly Dictionary<string, Texture> _known = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>They have to be read again when the game was mounted anew.</summary>
	public static void Forget() => _known.Clear();

	/// <summary>A picture by its name, or null when the installation doesn't have it.</summary>
	public static Texture Load( string name )
	{
		if ( string.IsNullOrEmpty( name ) || Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } mount ) return null;
		if ( _known.TryGetValue( name, out var known ) && (known is null || known.IsValid()) ) return known;
		return _known[name] = mount.FindMaterial( name ) is not { } material ? null : mount.Materials.LoadImage( material, $"cod4_hud_{name}" );
	}
}
