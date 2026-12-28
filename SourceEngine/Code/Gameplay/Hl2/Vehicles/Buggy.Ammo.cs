namespace Source1.Hl2;

public sealed partial class Buggy : Component.IPressable
{
	// Hit group 5 on Rig_Buggy.Frame, in chassis space. Use the existing use trace, not a second collider.
	static readonly BBox AmmoCrate = new( new Vector3( -103, -30, 19 ), new Vector3( -68, 30, 69 ) );
	static readonly (string, bool)[] BuggyClips = [("idle", true), ("ammo_open", false), ("ammo_close", false)];
	protected override (string, bool)[] Sequences => BuggyClips;
	TimeUntil _closeLid;

	bool UsingCrate( PlayerController player )
	{
		if ( !player.IsValid() || player == GetOccupant() ) return false;
		var ray = player.EyeTransform.ForwardRay.ToLocal( WorldTransform );
		return ray.Position.x < AmmoCrate.Mins.x && AmmoCrate.Trace( ray, player.ReachLength, out _ );
	}

	public override IPressable.Tooltip? GetTooltip( IPressable.Event e ) =>
		UsingCrate( e.Source as PlayerController ) ? new IPressable.Tooltip( "Take SMG ammo", "inventory_2", "" ) : base.GetTooltip( e );

	bool IPressable.CanPress( IPressable.Event e ) => CanPress( e ) || UsingCrate( e.Source as PlayerController );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( e.Source is not PlayerController player || !UsingCrate( player ) ) return Press( e );
		TakeAmmo( player );
		return true;
	}

	[Rpc.Host]
	void TakeAmmo( PlayerController player )
	{
		if ( !player.IsValid() || (player.Network.Owner ?? Connection.Host) != Rpc.Caller || !UsingCrate( player ) ) return;
		var inventory = player.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return;
		var ammo = GameResource.Load<BaseAmmoResource>( "mount://hl2/scripts/ammo/smg1.ammo" );
		if ( ammo is null || inventory.GiveAmmo( ammo, 300 ) <= 0 ) return;
		OpenLid();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void OpenLid()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( _closeLid <= 0 )
		{
			Animation.Play( "ammo_open" );
			PlaySound( "PropJeep.AmmoOpen" );
		}
		_closeLid = 2;
	}

	void AnimateLid()
	{
		if ( Animation.Current == "ammo_open" && _closeLid <= 0 )
		{
			Animation.Play( "ammo_close" );
			PlaySound( "PropJeep.AmmoClose" );
		}
		if ( Animation.Current == "ammo_close" && Animation.Finished ) Animation.Play( "idle" );
	}
}
