namespace Quake;

partial class MapBuilder
{
	private void ConfigureArcanePortal( BSP.Entity entity, Teleporter portal, int flags )
	{
		float speed = entity.GetFloat( "speed" );
		if ( speed > 0 ) portal.ExitSpeed = speed;
		portal.SuppressEffects = (flags & 32) != 0;
		if ( (flags & 2) == 0 )
		{
			string noise = entity.GetString( "noise" ) ?? "ambience/hum1.wav";
			float volume = entity.GetFloat( "volume" );
			AddAmbientSound( portal.GameObject, $"sound/{noise}", volume > 0 ? volume : 0.5f );
		}

		// STARTON takes precedence over STARTOFF and the implicit off state of a named portal.
		bool on = (flags & 4) != 0 || ((flags & 64) == 0 && string.IsNullOrEmpty( entity.TargetName ));
		var field = portal.GetComponent<Collider>();
		var hum = portal.GetComponent<SoundPointComponent>();
		var state = AddEntitySwitch( entity, on, false, hum.IsValid() ? [field, hum] : [field] );
		if ( state.IsValid() ) RegisterInput( entity.TargetName, state, nameof( state.TurnOn ) );
	}
}
