namespace Source1;

/// <summary>Source drops the start-asleep flag after the first wake, even for unlimited outputs.</summary>
[Hide]
public sealed class MapWakeOutput : Component
{
	[Property] public Doo OnAwakened { get; set; }

	internal static bool StartsAsleep( Component target ) =>
		target.GetComponent<Prop>( true )?.StartAsleep == true || target.GetComponent<Rigidbody>( true )?.StartAsleep == true;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var body = GetComponent<Rigidbody>();
		if ( !body.IsValid() )
		{
			Enabled = false;
			return;
		}
		if ( !body.PhysicsBody.IsValid() || body.Sleeping ) return;

		Enabled = false;
		RunDoo( OnAwakened, c => c.SetArgument( "user", GameObject ) );
	}
}
