using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

/// <summary>cof_interdooronoff toggles the lock on its named door or button.</summary>
[Hide]
public sealed class InterDoorLock : MapEntity
{
	[Property] public string DoorName { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost ) return;
		var target = Map?.Find( DoorName );
		if ( target is InterDoor door )
		{
			door.ToggleLock();
			return;
		}
		if ( target is not BrushMover mover ) return;
		var storyLock = mover.GameObject.GetComponent<BrushLock>() ?? mover.GameObject.AddComponent<BrushLock>();
		storyLock.Locked = !storyLock.Locked;
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}

[Hide]
public sealed class BrushLock : Component
{
	[Property, Sync( SyncFlags.FromHost )] public bool Locked { get; set; }
	[Property] public string RequiredItem { get; set; }
	[Property] public bool KeepItem { get; set; }
	[Property] public bool ActivateOnUnlock { get; set; }
	[Property] public string LockedMessage { get; set; }
	[Property] public string UnlockedMessage { get; set; }
	[Property] public SoundEvent UnlockedSound { get; set; }
	TimeUntil _unlockWait;
	internal bool Ready => _unlockWait <= 0;

	internal bool ApplyItem( StoryItem item, PlayerController player )
	{
		if ( !Locked || GetComponent<BrushMover>() is not { CanApplyStoryItem: true } mover ||
			!item.Spend( RequiredItem, KeepItem ) ) return false;
		Locked = false;
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) ShowUnlocked();
		if ( ActivateOnUnlock ) mover.Trigger( player.GameObject );
		else _unlockWait = 1;
		return true;
	}

	internal void ShowLocked() => ShowMessage( LockedMessage );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowUnlocked()
	{
		if ( UnlockedSound is not null ) Sound.Play( UnlockedSound, WorldPosition );
		ShowMessage( UnlockedMessage );
	}

	void ShowMessage( string message )
	{
		if ( string.IsNullOrEmpty( message ) ) return;
		Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
		{
			Text = message,
			Position = new Vector2( -1, 0.42f ),
			Color = Color.White,
			HoldTime = 3
		} );
	}
}
