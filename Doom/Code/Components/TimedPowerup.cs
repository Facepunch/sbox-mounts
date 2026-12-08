namespace Doom;

public abstract class TimedPowerup : Component, Component.IDamageable.IEvents
{
	[Sync( SyncFlags.FromHost )] public TimeUntil Remaining { get; set; }

	internal static T Give<T>( PlayerController player, float seconds ) where T : TimedPowerup, new()
	{
		var power = player.GetComponent<T>();
		if ( power.IsValid() ) power.Remaining = seconds;
		else
		{
			power = player.GameObject.AddComponent<T>();
			power.Remaining = seconds;
			if ( player.Network.Active ) player.Network.Refresh( power );
		}
		return power;
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && death.Victim == GameObject ) Remaining = 0;
	}
}
