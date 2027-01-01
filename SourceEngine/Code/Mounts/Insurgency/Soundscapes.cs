using System;

namespace Source1.Insurgency;

public sealed partial class Mount
{
	private static void ResolveSoundscapeProxies( List<MapEntity> entities )
	{
		// Proxies can precede their targets. Match the first named soundscape in BSP order.
		var targets = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entity in entities )
		{
			if ( entity.Get( "classname" ) != "env_soundscape" ) continue;
			var target = entity.Get( "targetname" );
			var name = entity.Get( "soundscape" );
			if ( !string.IsNullOrWhiteSpace( target ) && !string.IsNullOrWhiteSpace( name ) )
				targets.TryAdd( target, name );
		}

		// Only inherit the soundscape. The native loader uses the proxy's own position,
		// radius and StartDisabled state and handles playback for all points alike.
		for ( int i = 0; i < entities.Count; i++ )
		{
			var proxy = entities[i];
			if ( proxy.Get( "classname" ) != "env_soundscape_proxy" ) continue;
			if ( !targets.TryGetValue( proxy.Get( "MainSoundscapeName", "" ), out var name ) ) continue;

			var fields = new Dictionary<string, string>( proxy.Values, StringComparer.OrdinalIgnoreCase )
			{
				["classname"] = "env_soundscape",
				["soundscape"] = name
			};
			entities[i] = new MapEntity( fields );
		}
	}
}
