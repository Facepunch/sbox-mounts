using Sandbox;
using Sandbox.Movement;
using Sandbox.Npcs;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A Clot's grab (KF's <c>ZombieClot</c> grapple): the player can still look around and shoot, but can't walk away
/// until the Clot dies or loses its hold. It is a move mode, as the Sandbox game's <c>NoclipMoveMode</c> is: while
/// held it outscores every other mode (noclip included) and asks for no movement. It is added by <see cref="Hold"/>
/// on the client that moves the player, and removes itself once the hold ends.
/// </summary>
[Title( "Killing Floor Grabbed" )]
[Category( "Killing Floor" )]
[Icon( "front_hand" )]
public sealed class KfGrabbedMoveMode : MoveMode
{
	/// <summary>The Clot holding the player.</summary>
	[Property] public GameObject Grabber { get; set; }

	/// <summary>How far (world inches) the Clot can be before it loses its hold, such as when it is knocked back.</summary>
	const float Reach = 100;

	bool Held => Grabber.IsValid() && Grabber.GetComponent<BaseNpc>() is { Health: > 0 }
		&& Grabber.WorldPosition.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) < Reach;

	/// <summary>
	/// Grabs <paramref name="player"/> on the client that owns it. Called on the host by the Clot's swing.
	/// </summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	public static void Hold( GameObject player, GameObject clot )
	{
		if ( player?.GetComponentInParent<PlayerController>() is not { } controller || controller.IsProxy ) return;
		var mode = controller.GetComponent<KfGrabbedMoveMode>() ?? controller.AddComponent<KfGrabbedMoveMode>();
		mode.Grabber = clot;
	}

	public override int Score( PlayerController controller ) => Held ? 10000 : -1000;

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input ) => Vector3.Zero;

	public override void AddVelocity()
	{
		// Stand still but keep falling, so a player grabbed on a slope or in the air settles onto the ground.
		var body = Controller.Body;
		body.Velocity = body.Velocity.WithX( 0 ).WithY( 0 );
	}

	protected override void OnUpdate()
	{
		if ( !IsProxy && !Held ) Destroy();
	}
}
