namespace EvolutionEngine.Formats;

/// <summary>Sounds that belong to a state, such as the start, the hum and the end of an engine.</summary>
internal sealed record SoundSequence( SoundSequence.Channel[] Channels )
{
	/// <param name="Wait">How long before it plays, in seconds.</param>
	public readonly record struct Step( string Sound, (float Min, float Max) Wait );

	/// <summary>Channels play at the same time, and the steps of each one after the other.</summary>
	/// <param name="Repeats">Whether the events start over until the state ends.</param>
	public sealed record Channel( Step[] Startup, Step[] Events, Step[] Shutdown, bool Repeats );

	/// <summary>Returns null when the game has no such sequence.</summary>
	public static SoundSequence Read( PackagesBin packages, string path )
	{
		if ( string.IsNullOrEmpty( path ) || !packages.Contains( path ) ) return null;
		var folder = PackagesBin.FolderOf( path );
		return new( (PropertyNode.Parse( packages.ReadText( path ) )["Channels"]?.Children ?? []).Select( x => new Channel( Steps( x["Startup"] ), Steps( x["Events"] ), Steps( x["Shutdown"] ), x["LoopCount"]?.Number == 0 ) ).ToArray() );

		Step[] Steps( PropertyNode list ) => list?.Children.Where( x => PropertyNode.IsSet( x["Sound"]?.Value ) ).Select( x => new Step( PackagesBin.ResolvePath( folder, x["Sound"].Value ), x["Latency"]?.Range ?? default ) ).ToArray() ?? [];
	}
}
