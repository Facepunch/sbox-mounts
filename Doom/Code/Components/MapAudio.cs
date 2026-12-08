namespace Doom;

[Library]
internal static class MapAudio
{
	internal static void PlayGlobal( SoundEvent sound ) => Play( sound, null );

	internal static void Play( SoundEvent sound, Vector3? position, PlayerController owner = null )
	{
		if ( sound?.ResourcePath is { } path ) PlaySound( path, position, owner );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public static void PlaySound( string path, Vector3? position, PlayerController owner )
	{
		if ( Application.IsHeadless || GameResource.Load<SoundEvent>( path ) is not { } sound ) return;
		if ( position is { } point && !(owner.IsValid() && !owner.IsProxy) ) Sound.Play( sound, point );
		else PlayAtListener( sound );
	}

	internal static SoundHandle PlayAtListener( SoundEvent sound )
	{
		if ( Application.IsHeadless || sound is null || Game.ActiveScene?.Camera is not { IsValid: true } camera ) return null;

		// A scene voice at the camera keeps the listener's room reverb. UI voices bypass it.
		var handle = camera.GameObject.PlaySound( sound );
		if ( !handle.IsValid() ) return null;
		handle.SpacialBlend = 0;
		handle.DopplerScale = 0;
		handle.DistanceAttenuation = false;
		handle.AirAbsorption = false;
		handle.OcclusionEnabled = false;
		return handle;
	}
}
