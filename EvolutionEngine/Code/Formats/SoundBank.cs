namespace EvolutionEngine.Formats;

/// <summary>What the game plays by name: one of several recordings, at a random volume and pitch.</summary>
/// <param name="Samples">The paths of the recordings.</param>
/// <param name="Gain">In decibels, without that of the mixing group.</param>
/// <param name="Radii">Where the sound starts to fade and where it is gone, in metres.</param>
/// <param name="MixingGroup">The path of a volume control that the sound shares with others, or null.</param>
/// <param name="Replaces">A new sound of this group ends the one before. Null lets them overlap.</param>
/// <param name="FadeTime">How long the end takes, in seconds.</param>
internal sealed record SoundBank( string[] Samples, (float Min, float Max) Gain, (float Min, float Max) Pitch, (float Min, float Max) Radii, string MixingGroup, string Replaces, float FadeTime )
{
	/// <summary>The path of the sound for the player who makes it, or null when there is no other.</summary>
	public string Local { get; private init; }
	/// <summary>The path of a list of curves that change it with the speed, or null.</summary>
	public string Curves { get; private init; }
	public bool Loops { get; private init; }

	/// <summary>Returns null when the file is not a bank, or has no recordings.</summary>
	public static SoundBank Read( CachePackage headers, string path )
	{
		if ( !headers.Contains( path ) ) return null;
		var reader = new AssetReader( headers.Read( path ) );
		reader.Skip( 16 ); // hash
		for ( int i = reader.Count( 4 ); i > 0; i-- ) reader.String(); // source files
		var properties = PropertyNode.Parse( reader.String() );

		var folder = PackagesBin.FolderOf( path );
		var samples = properties["Samples"]?.Children.Select( x => x["Sample"]?.Value ).Where( PropertyNode.IsSet ).Select( x => PackagesBin.ResolvePath( folder, x ) ).Where( headers.Contains ).ToArray();
		if ( samples is not { Length: > 0 } ) return null;
		var defaults = properties["BankDefaults"];
		(float, float) Range( string key, float normal ) => defaults?[key]?.Range ?? (normal, normal);
		string Name( string key ) => defaults?[key]?.Value is { } name && PropertyNode.IsSet( name ) ? name : null;
		return new( samples, Range( "Gain", 0 ), Range( "Pitch", 1 ), defaults?["AttenuationRadii"]?.Range ?? (2, 40), Name( "MixingGroup" ), Name( "OverrideGroup" ), defaults?["DecayTime"]?.Number ?? 0.2f )
		{
			Local = Link( "LocalBank" ),
			Curves = Link( "InstanceRtpcContainer" ),
			Loops = properties["Samples"].Children[0]["PlayMode"]?.Value == "LOOPING"
		};
		string Link( string key ) => properties[key]?.Value is { } link && PropertyNode.IsSet( link ) ? PackagesBin.ResolvePath( folder, link ) : null;
	}
}
