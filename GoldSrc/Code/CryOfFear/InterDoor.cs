using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class InterDoorExit : MapEntity;

/// <summary>Same-map doorway joined to an inter_door_exit.</summary>
[Hide]
public sealed class InterDoor : MapEntity, Component.IPressable
{
	const float Reach = 128;

	[Property] public bool LockedInitially { get; set; }
	[Property] public string RequiredItem { get; set; }
	[Property] public bool KeepItem { get; set; }
	[Property] public string LockedMessage { get; set; }
	[Property] public string UnlockedMessage { get; set; }
	[Property] public SoundEvent LockedSound { get; set; }
	[Property] public SoundEvent UnlockedSound { get; set; }
	[Property] public SoundEvent OpenSound { get; set; }
	[Property] public SoundEvent CloseSound { get; set; }

	string LockKey => $"cof_interdoor_lock:{EntityIndex}";
	TimeUntil _unlockWait;
	public bool Locked => Map?.GetGlobal( LockKey ) switch
	{
		1 => true,
		-1 => false,
		_ => LockedInitially
	};

	internal void ToggleLock() => Map.SetGlobal( LockKey, Locked ? -1 : 1 );

	internal bool ApplyItem( StoryItem item, PlayerController player )
	{
		if ( !CanTrigger || !Map.IsValid() || !Locked || !item.Spend( RequiredItem, KeepItem ) ) return false;
		Map.SetGlobal( LockKey, -1 );
		_unlockWait = 1;
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) Notify( true );
		return true;
	}

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return false;
		UseDoor( player );
		return true;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( activator?.GetComponentInParent<PlayerController>() is { } player ) UseDoor( player );
	}

	[Rpc.Host]
	void UseDoor( PlayerController player )
	{
		if ( !CanTrigger || _unlockWait > 0 || !player.IsValid() || MapState.PlayerVitals( player ) is not { Health: > 0 } ||
			(Rpc.Caller is not null && (player.Network.Owner ?? Connection.Local) != Rpc.Caller) ||
			(player.WorldPosition - WorldPosition).LengthSquared > Reach * Reach )
			return;

		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) )
		{
			if ( Locked ) Notify( false );
			else if ( Map?.Find( Target ) is InterDoorExit exit )
				Traverse( player, exit.WorldTransform );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Notify( bool unlocked )
	{
		var sound = unlocked ? UnlockedSound : LockedSound;
		if ( sound is not null ) Sound.Play( sound, WorldPosition );
		Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
		{
			Text = unlocked ? UnlockedMessage : LockedMessage,
			Position = new Vector2( -1, 0.42f ),
			Color = Color.White,
			HoldTime = 3
		} );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Traverse( PlayerController player, Transform destination )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		if ( OpenSound is not null ) Sound.Play( OpenSound, WorldPosition );
		MovementTrigger.Teleport( player.GameObject, destination );
		if ( CloseSound is not null ) Sound.Play( CloseSound, destination.Position );
	}
}
