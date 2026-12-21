using Door = Sandbox.Mapping.Door;

namespace Quake;

[Hide]
public sealed class Electrodes : Component
{
	[Property] public Door First { get; set; }
	[Property] public Door Second { get; set; }
	[Property] public Chthon Boss { get; set; }
	[Property] public Model Bolt { get; set; }
	[Property] public string PowerSound { get; set; }

	private readonly LightningBeam beam = new();
	private TimeUntil stop, refresh;
	private bool discharging;
	private bool firstAutoClose, secondAutoClose;

	public void Activate()
	{
		if ( !Networking.IsHost || discharging || !First.IsValid() || !Second.IsValid()
			|| First.State != Second.State || First.State is not (Door.DoorState.Open or Door.DoorState.Closed) ) return;
		firstAutoClose = First.AutoClose;
		secondAutoClose = Second.AutoClose;
		First.AutoClose = Second.AutoClose = false;
		discharging = true;
		stop = 1;
		refresh = 0;
		if ( PowerSound is not null ) MapAudio.Play( PowerSound, WorldPosition );
		if ( First.State == Door.DoorState.Open && Boss.IsValid() ) Boss.Shock();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !discharging ) return;
		if ( stop <= 0 || !First.IsValid() || !Second.IsValid() )
		{
			ResetDoors();
			return;
		}
		if ( refresh > 0 ) return;
		refresh = 0.1f;
		var a = Tip( First );
		var b = Tip( Second );
		Show( a, b - (b - a).Normal * 100 );
	}

	private static Vector3 Tip( Door door )
	{
		var bounds = door.GetComponent<Collider>()?.GetWorldBounds();
		return bounds is { } box ? box.Center.WithZ( box.Mins.z - 16 ) : door.WorldPosition;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Show( Vector3 a, Vector3 b )
	{
		if ( !Application.IsHeadless ) beam.Show( Scene.SceneWorld, Bolt, a, b );
	}

	private void ResetDoors()
	{
		discharging = false;
		if ( First.IsValid() ) { First.AutoClose = firstAutoClose; First.Close(); }
		if ( Second.IsValid() ) { Second.AutoClose = secondAutoClose; Second.Close(); }
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost && discharging ) ResetDoors();
		beam.Clear();
	}
}
