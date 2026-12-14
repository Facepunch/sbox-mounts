using Sandbox.Mapping;

namespace Quake.Mods.Copper;

[Hide]
public sealed class TargetState : Component
{
	[Property] public Component Map { get; set; }
	[Property] public Component Source { get; set; }
	[Property] public float Value { get; set; }
	[Property] public int Maximum { get; set; }
	[Property] public bool Cooperative { get; set; }
	[Property] public bool Compare { get; set; }
	[Property] public bool Inverse { get; set; }
	[Property] public int Comparison { get; set; }
	[Property] public Doo Output { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string MessageSound { get; set; }
	internal bool Locked { get; set; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || Locked ) return;
		if ( !Compare )
		{
			if ( Maximum == -4 ) Maximum = PlayerCount.ForMode( Cooperative );
			int limit = System.Math.Max( Maximum, 1 );
			Value += Inverse ? -1 : 1;
			if ( Value < 0 && Inverse ) Value = limit;
			else if ( Value > limit && !Inverse ) Value = 0;
			return;
		}
		if ( !Source.IsValid() ) return;
		float actual = ReadState( Source );
		bool matches = Comparison switch
		{
			2 => actual > Value, 3 => actual >= Value,
			4 => actual < Value, 5 => actual <= Value,
			_ => actual == Value
		};
		if ( matches != Inverse ) _ = Fire( user );
	}

	private static float ReadState( Component source ) => source switch
	{
		TargetState state => state.Value,
		TriggerCounter counter => counter.Progress,
		Door door => DoorState( door ),
		DoorLock gate => DoorState( gate.Door ),
		PlatformTrigger platform => platform.AwaitActivation ? 2 : (int)platform.Lift.State,
		LockableButton lockedButton => lockedButton.State,
		Button button when button.IsAnimating => button.IsOn ? 2 : 3,
		Button button => button.IsOn ? 0 : 1,
		SwitchableLight light => light.IsOn ? 1 : 0,
		_ => 0
	};

	private static int DoorState( Door door ) => door.State switch
	{
		Door.DoorState.Open => 0, Door.DoorState.Closed => 1,
		Door.DoorState.Opening => 2, _ => 3
	};

	private async Task Fire( GameObject user )
	{
		var map = Map;
		var output = Output;
		string message = Message, sound = MessageSound;
		if ( Delay > 0 ) await GameTask.DelaySeconds( Delay );
		if ( !map.IsValid() ) return;
		TriggerMessage.Show( map, user, message, sound );
		if ( output is not null ) map.RunDoo( output, c => c.SetArgument( "user", user.IsValid() ? user : null ) );
	}
}
