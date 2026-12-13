namespace Quake;

[Hide]
public sealed class PickupFeedback : Component
{
	private TimeUntil fade;

	internal static void Show( PlayerController player, string message )
	{
		var owner = player.Network.Owner;
		if ( owner is null && Networking.IsActive ) return;
		using var recipient = owner is null ? null : Rpc.FilterInclude( owner );
		Notify( message );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void Notify( string message )
	{
		if ( Application.IsHeadless || Game.ActiveScene?.Camera is not { } camera ) return;
		if ( message is not null ) Sandbox.Platform.Chat.AddText( message );
		camera.GetOrAddComponent<PickupFeedback>().fade = 0.5f;
	}

	protected override void OnUpdate()
	{
		if ( fade <= 0 )
		{
			Destroy();
			return;
		}
		if ( Scene.Camera is not { } camera ) return;
		using var painter = camera.BeginOverlay();
		painter.Fill = new Color( 215 / 255f, 186 / 255f, 69 / 255f, fade * (100 / 255f) );
		painter.Rect( painter.Bounds );
	}
}
