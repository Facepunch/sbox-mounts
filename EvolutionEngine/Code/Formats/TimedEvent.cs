using System;

namespace EvolutionEngine.Formats;

/// <summary>Something that happens during an animation.</summary>
/// <param name="Time">As a fraction of the clip.</param>
/// <param name="Param">Tells events with the same name apart. For attacks this is the limb.</param>
internal readonly record struct TimedEvent( float Time, string Name, int Param )
{
	/// <summary>
	/// Changes to the events are in the properties, and those that the animation was made with in its file. Returns the
	/// first list that has a wanted event, in order of time.
	/// </summary>
	public static TimedEvent[] Read( PackagesBin packages, CachePackage headers, string clip, Func<string, bool> wanted )
	{
		foreach ( var path in packages.Contains( clip ) ? packages.Lineage( clip ) : [clip] )
		{
			var texts = new List<string>();
			if ( packages.Contains( path ) ) texts.Add( packages.ReadText( path ) );
			if ( headers.Contains( path ) )
			{
				var reader = new AssetReader( headers.Read( path ) );
				texts.Add( AssetHeader.Read( ref reader ).Attributes );
			}
			foreach ( var text in texts )
			{
				var events = PropertyNode.Parse( text )["Events"]?.Children.Where( x => x["Event"] is not null )
					.Select( x => new TimedEvent( x["Time"]?.Number ?? 0, x["Event"].Value, (int)(x["Param"]?.Number ?? 0) ) ).OrderBy( x => x.Time ).ToArray();
				if ( events?.Any( x => wanted( x.Name ) ) == true ) return events;
			}
		}
		return [];
	}
}
