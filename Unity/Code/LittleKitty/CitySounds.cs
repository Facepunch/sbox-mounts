namespace Unity;

internal static class CitySounds
{
	const float Distance = 1000;

	/// <summary>Plays one of the game's sounds that are numbered after the same name.</summary>
	public static void Play( string name, Vector3 position, GameObject parent = null )
	{
		if ( name is null || Application.IsHeadless ) return;
		var options = Sandbox.Mounting.Directory.Get( "littlekitty" )?.GetAll( ResourceType.Sound )
			.Where( r => r.Name.StartsWith( name, StringComparison.Ordinal ) && r.Name.AsSpan( name.Length ).TrimStart( " _0123456789" ).IsEmpty ).ToArray();
		if ( options is not { Length: > 0 } || SoundFile.Load( Game.Random.FromArray( options ).Path ) is not { } file ) return;
		var sound = Sound.PlayFile( file );
		if ( !sound.IsValid() ) return;
		sound.Position = position;
		sound.Distance = Distance;
		if ( !parent.IsValid() ) return;
		sound.Parent = parent;
		sound.FollowParent = true;
	}
}
