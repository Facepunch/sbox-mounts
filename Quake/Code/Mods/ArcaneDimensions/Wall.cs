namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class Wall : Component
{
	[Property] public EntitySwitch State { get; set; }
	[Property] public SwitchableWall Frames { get; set; }

	public void Activate()
	{
		if ( !Networking.IsHost || !State.IsValid() ) return;
		if ( State.AwaitingFirstUse ) State.TurnOn();
		else if ( State.IsOn && Frames.IsValid() ) Frames.Toggle();
	}
}
