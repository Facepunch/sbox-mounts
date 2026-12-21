namespace Quake.Mods.Copper;

[Hide]
public sealed class TargetLock : Component
{
	[Property] public HurtField[] HurtFields { get; set; } = [];
	[Property] public LevelExit[] Exits { get; set; } = [];
	[Property] public MapTrigger[] Triggers { get; set; }
	[Property] public TriggerRelay[] Relays { get; set; } = [];
	[Property] public DoorLock[] Doors { get; set; }
	[Property] public LockableButton[] Buttons { get; set; }
	[Property] public PathCorner[] Corners { get; set; }
	[Property] public PlatformTrigger[] Platforms { get; set; } = [];
	[Property] public CoopStart[] Starts { get; set; } = [];
	[Property] public TargetState[] States { get; set; } = [];
	[Property] public bool StartsLocked { get; set; }
	[Property] public bool LockOnly { get; set; }
	[Property] public bool UnlockOnly { get; set; }

	private bool? nextUnlock;

	protected override async void OnStart()
	{
		if ( !Networking.IsHost || !StartsLocked ) return;
		await GameTask.DelaySeconds( 0.25f );
		if ( this.IsValid() ) Activate();
	}

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		bool unlock = nextUnlock ?? (UnlockOnly && !StartsLocked);
		foreach ( var field in HurtFields )
			if ( field.IsValid() ) field.Locked = !unlock;
		foreach ( var exit in Exits )
			if ( exit.IsValid() ) exit.SetLocked( !unlock );
		foreach ( var trigger in Triggers )
			if ( trigger.IsValid() ) trigger.Locked = !unlock;
		foreach ( var relay in Relays )
			if ( relay.IsValid() ) relay.Locked = !unlock;
		foreach ( var door in Doors )
			if ( door.IsValid() ) door.SetLocked( !unlock );
		foreach ( var button in Buttons )
			if ( button.IsValid() ) button.SetLocked( !unlock );
		foreach ( var corner in Corners )
			if ( corner.IsValid() ) corner.Locked = !unlock;
		foreach ( var platform in Platforms )
			if ( platform.IsValid() ) platform.SetLocked( !unlock );
		foreach ( var start in Starts )
			if ( start.IsValid() ) start.Toggle();
		foreach ( var state in States )
			if ( state.IsValid() ) state.Locked = !unlock;
		nextUnlock = UnlockOnly || (!LockOnly && !unlock);
	}
}
