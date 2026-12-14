namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class KeyTrigger : Component, Component.ITriggerListener
{
	[Property] public KeyRing.KeyColor Key { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string LockedSound { get; set; }
	[Property] public string UnlockSound { get; set; }
	[Property] public Doo OnUnlock { get; set; }
	private TimeUntil nextAttempt;
	private Collider field;

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player ) return;
		field = self;
		Activate( player.GameObject );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || nextAttempt > 0 || !field.IsValid() ) return;
		foreach ( var other in field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player ) continue;
			Activate( player.GameObject );
			return;
		}
		field = null;
	}

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || nextAttempt > 0 || !user.IsValid() || user.GetComponent<PlayerController>() is not { } player ) return;
		nextAttempt = 2;
		var ring = user.GetComponent<KeyRing>();
		if ( !ring.IsValid() || (ring.Keys & Key) == 0 )
		{
			MapSecrets.ShowMessage( Message, user.Network.Owner );
			if ( LockedSound is not null ) MapAudio.Play( LockedSound, WorldPosition );
			return;
		}

		ring.Keys &= ~Key;
		if ( UnlockSound is not null ) MapAudio.Play( UnlockSound, WorldPosition );
		player.RunDoo( OnUnlock, c => c.SetArgument( "user", user ) );
		GameObject.Destroy();
	}
}
