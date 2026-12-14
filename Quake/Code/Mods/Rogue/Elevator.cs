namespace Quake.Mods.Rogue;

[Hide]
public sealed class Elevator : Component
{
	[Property] public Train Car { get; set; }
	private TimeUntil ready;
	private bool travelling;

	protected override void OnStart() => ready = 2;

	protected override void OnFixedUpdate()
	{
		if ( !travelling || !Car.IsValid() || Car.IsMoving ) return;
		travelling = false;
		ready = 2;
	}

	public void Call( int landing, int direction )
	{
		if ( !Networking.IsHost || travelling || ready > 0 || !Car.IsValid() || Car.Route is not { Length: >= 2 } route ) return;
		float spacing = route[1].Position.z - route[0].Position.z;
		int floor = (int)System.MathF.Round( (WorldPosition.z - route[0].Position.z) / spacing );
		int destination = landing == floor ? floor + direction : landing;
		ready = 2;
		if ( (uint)destination >= route.Length ) return;
		travelling = true;
		Car.MoveToStop( destination );
	}
}
