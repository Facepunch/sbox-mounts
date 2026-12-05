using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class WheelchairTrigger : MapEntity
{
	const string BrowningPickup = "mount://cof/entities/items/weapon_browning_wheelchair.prefab";

	[Property] public string StartMarker { get; set; }
	[Property] public bool Disembark { get; set; }

	readonly HashSet<WheelchairDrive> _started = [];

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		var player = activator?.GetComponentInParent<PlayerController>();
		if ( Disembark )
		{
			var ride = player?.GetComponent<WheelchairDrive>();
			if ( ride is not { Riding: true } )
				ride = Scene.GetAllComponents<WheelchairDrive>().FirstOrDefault( chair => chair.Riding );
			if ( ride is null ) return;
			ride.Park( Map.IsValid() ? Map.GameObject : GameObject );
			ride.Exit();
			return;
		}
		if ( !player.IsValid() || MapState.PlayerVitals( player ) is not { Health: > 0 } vitals ||
			player.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ) return;

		var drive = player.GameObject.GetOrAddComponent<WheelchairDrive>();
		if ( drive.Riding ) return;
		var browning = inventory.Items.OfType<WheelchairBrowning>().FirstOrDefault();
		var reserveClips = browning.IsValid() ? 4 : 3;
		browning ??= inventory.Pickup( BrowningPickup ) as WheelchairBrowning;
		if ( !browning.IsValid() ) return;

		inventory.GiveAmmo( browning.PrimaryAmmoType, reserveClips * browning.ClipMaxSize );
		inventory.Switch( browning );
		vitals.Health = System.MathF.Min( 100, vitals.MaxHealth );

		var origin = Map?.Find( StartMarker )?.WorldPosition ?? player.WorldPosition;
		MovementTrigger.TeleportFromHost( player, new Transform( origin, WorldRotation ) );
		drive.Scenario = Map;
		drive.DeathHandled = false;
		drive.Riding = true;
		_started.Add( drive );
		if ( player.Network.Active ) player.Network.Refresh( drive );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	protected override void OnDestroy()
	{
		if ( Networking.IsHost )
			foreach ( var drive in _started )
				if ( drive.IsValid() ) drive.Exit();
	}
}
