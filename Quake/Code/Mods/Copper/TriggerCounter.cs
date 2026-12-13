namespace Quake.Mods.Copper;

[Hide]
public sealed class TriggerCounter : Component
{
	[Property] public Component Map { get; set; }
	[Property] public Doo Output { get; set; }
	[Property] public int Required { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public bool Cooperative { get; set; }
	[Property] public bool Silent { get; set; }
	[Property] public bool EagerReset { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string Talk { get; set; }
	[Property] public bool UseTalkOnCompletion { get; set; }

	internal int Progress { get; private set; }
	private TimeUntil cooldown;
	private TimeUntil resetAt;
	private GameObject lastUser;
	private bool resetScheduled, watchingReset;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || cooldown > 0 ) return;
		if ( Required == -4 ) Required = PlayerCount.ForMode( Cooperative );
		if ( Required <= 0 ) return;
		ResetIfDue();
		lastUser = user;
		Progress++;
		int remaining = Required - Progress;
		if ( remaining < 0 ) return;
		var player = user.IsValid() ? user.GetComponent<PlayerController>() : null;
		if ( remaining > 0 )
		{
			if ( EagerReset && Wait > 0 )
			{
				resetAt = Wait;
				resetScheduled = true;
				if ( !watchingReset ) _ = WatchReset();
			}
			if ( !Silent && player.IsValid() )
			{
				string message = remaining switch
				{
					>= 6 => "There are more to go ...",
					>= 3 => $"There are {remaining} more to go ...",
					_ => $"Only {remaining} more to go ..."
				};
				MapSecrets.ShowMessage( message, player.Network.Owner );
			}
			return;
		}
		resetScheduled = false;
		if ( Wait >= 0 ) Progress = 0;
		cooldown = Wait;
		if ( player.IsValid() ) TriggerMessage.Show( Map, user, Message, UseTalkOnCompletion ? Talk : null );
		if ( Map.IsValid() && Output is not null ) Map.RunDoo( Output, c => c.SetArgument( "user", user ) );
	}

	private async Task WatchReset()
	{
		watchingReset = true;
		while ( resetScheduled && resetAt > 0 )
		{
			await GameTask.DelaySeconds( resetAt );
			if ( !this.IsValid() ) return;
		}
		watchingReset = false;
		ResetIfDue();
	}

	private void ResetIfDue()
	{
		if ( !resetScheduled || resetAt > 0 ) return;
		resetScheduled = false;
		Progress = 0;
		if ( !Silent && lastUser.IsValid() && lastUser.GetComponent<PlayerController>().IsValid() )
			TriggerMessage.Show( Map, lastUser, "Counter has reset!", Talk );
	}
}
