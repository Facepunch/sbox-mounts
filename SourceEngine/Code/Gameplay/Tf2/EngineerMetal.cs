using System;

namespace Source1.Tf2;

/// <summary>A building the wrench can repair, upgrade or speed up.</summary>
public interface IEngineerBuilding : ITf2Building
{
	/// <summary>Host-validated service request. The wrench passes the swinging player's root object.</summary>
	void RequestService( GameObject source );

	/// <summary>Blows the building up. Host only.</summary>
	void Demolish();

	/// <summary>Whether the Engineer can pick it up now: built, not upgrading, not mid-teleport.</summary>
	bool CanPickUp { get; }
}

/// <summary>The Engineer's metal, as the current <see cref="ITf2Rules"/> keep it.</summary>
internal static class EngineerMetal
{
	/// <summary>The most metal an Engineer carries in TF2.</summary>
	public const int MaxMetal = 200;

	static PlayerController ControllerOf( GameObject player )
	{
		if ( !player.IsValid() ) return null;
		var controller = player.GetComponentInParent<PlayerController>();
		return controller.IsValid() ? controller : player.GetComponentInChildren<PlayerController>();
	}

	/// <summary>True if the player has the wrench out. Buildings are only serviced by hitting them with it.</summary>
	public static bool HoldsWrench( PlayerController player ) =>
		player.IsValid() && player.GetComponentsInChildren<Wrench>().Any( x => x.IsActive );

	/// <summary>True if the player carries the wrench or a PDA. Only they collect metal from dispensers and cabinets.</summary>
	public static bool IsEngineer( GameObject player )
	{
		var controller = ControllerOf( player );
		return controller.IsValid() && controller.GetComponentsInChildren<BaseInventoryItem>( true ).Any( x => x is Wrench or BuildPda or DestroyPda );
	}

	public static int Get( GameObject player ) => ControllerOf( player ) is { } controller ? Tf2Teams.Rules.MetalOf( controller ) : 0;

	/// <summary>Removes up to <paramref name="amount"/> metal and returns how much was actually taken. Host only.</summary>
	public static int Take( GameObject player, int amount ) => ControllerOf( player ) is { } controller ? Tf2Teams.Rules.TakeMetal( controller, amount ) : 0;

	/// <summary>Adds metal up to the Engineer's cap and returns how much was actually added. Host only.</summary>
	public static int Give( GameObject player, int amount ) =>
		IsEngineer( player ) && ControllerOf( player ) is { } controller ? Tf2Teams.Rules.GiveMetal( controller, amount ) : 0;
}

/// <summary>
/// Host housekeeping for Engineers: a player who leaves has their buildings blown up, and a carried building keeps
/// its blueprint out.
/// </summary>
public sealed class EngineerCleanup : GameObjectSystem<EngineerCleanup>
{
	TimeUntil _nextCheck;

	public EngineerCleanup( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, Check, "Tf2EngineerCleanup" );
	}

	void Check()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		KeepCarriedBlueprints();
		if ( !Networking.IsActive || _nextCheck > 0 ) return;
		_nextCheck = 1;
		var connected = Connection.All.Select( x => x.Id ).ToHashSet();
		bool Gone( Guid id ) => id != Guid.Empty && !connected.Contains( id );

		foreach ( var builder in Scene.GetAllComponents<BuiltBy>().Where( x => Gone( x.Player ) ).ToList() )
			if ( builder.GameObject.GetComponent<IEngineerBuilding>() is { } building ) building.Demolish();
	}

	/// <summary>TF2 doesn't let an Engineer put away a building they're carrying, so the Construction PDA comes straight back out.</summary>
	void KeepCarriedBlueprints()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var inventory = player.GameObject.GetComponent<BaseInventoryComponent>();
			if ( inventory?.Items.OfType<BuildPda>().FirstOrDefault( x => x.Carried.IsValid() ) is { } pda && inventory.ActiveItem != pda )
				inventory.Switch( pda, true );
		}
	}
}
