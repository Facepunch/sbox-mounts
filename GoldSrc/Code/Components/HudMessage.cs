using Sandbox;

namespace GoldSrc.Maps;

/// <summary>
/// env_message. Puts a titles.txt entry on screen, plays its sound, then fires its target like
/// any other trigger. CMessage::Use ignores the use type it was called with.
/// </summary>
[Title( "GoldSrc Message" )]
[Icon( "subtitles" )]
public class HudMessage : MapEntity
{
	[Property] public TitleMessage Message { get; set; }

	/// <summary>The "messagesound" key.</summary>
	[Property] public SoundEvent Sound { get; set; }

	/// <summary>SF_MESSAGE_ONCE - CMessage removes itself once it has been used.</summary>
	[Property] public bool FireOnce { get; set; }
	[Property] public bool AllPlayers { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || _fired && FireOnce ) return;
		_fired = true;
		if ( AllPlayers ) Show();
		else
		{
			var player = activator.IsValid() ? activator.GetComponentInParent<PlayerController>() : null;
			if ( !player.IsValid() ) player = Scene.GetAllComponents<PlayerController>().FirstOrDefault();
			ShowTo( player );
		}

		if ( Sound is not null ) PlaySound();
		Fire( OnTrigger, GameObject, detached: FireOnce );
		if ( FireOnce ) Kill();
	}

	internal void ShowTo( PlayerController player )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return;
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) Show();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Show()
	{
		if ( !Application.IsDedicatedServer ) Scene.GetSystem<MessageDisplay>().Show( Message );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlaySound() => global::Sandbox.Sound.Play( Sound, WorldPosition );

	private bool _fired;

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}

[Hide]
public sealed class ChapterTitle : HudMessage
{
	protected override async void OnStart()
	{
		if ( !Networking.IsHost ) return;
		await Task.DelaySeconds( 0.3f );
		while ( IsValid )
		{
			if ( Scene.GetAllComponents<PlayerController>().FirstOrDefault() is {} player )
			{
				Trigger( player.GameObject );
				return;
			}
			await Task.DelaySeconds( 0.2f );
		}
	}
}
