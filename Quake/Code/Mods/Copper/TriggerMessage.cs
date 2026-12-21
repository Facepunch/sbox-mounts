namespace Quake.Mods.Copper;

internal static class TriggerMessage
{
	internal static void Show( Component map, GameObject user, string message, string sound )
	{
		if ( string.IsNullOrEmpty( message ) ) return;
		var player = user.IsValid() ? user.GetComponent<PlayerController>() : null;
		MapSecrets.ShowMessage( message, player?.Network.Owner );
		if ( sound is null ) return;
		if ( player.IsValid() ) MapAudio.Play( sound, player.WorldPosition );
		else foreach ( var listener in map.Scene.GetAllComponents<PlayerController>() )
			MapAudio.Play( sound, listener.WorldPosition );
	}
}
