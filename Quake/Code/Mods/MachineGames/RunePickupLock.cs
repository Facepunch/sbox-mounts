namespace Quake.Mods.MachineGames;

[Hide]
public sealed class RunePickupLock : Component
{
	[Property] public RuneProgress Progress { get; set; }
	private bool initialized;

	protected override async void OnStart()
	{
		if ( !Networking.IsHost ) return;
		await GameTask.DelaySeconds( 0.8f );
		if ( this.IsValid() ) Activate();
	}

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		foreach ( var rune in Scene.GetAllComponents<Rune>() )
			if ( rune.Progress == Progress && rune.GetComponent<BoxCollider>( true ) is { } trigger )
				trigger.Enabled = initialized;
		initialized = true;
	}
}
