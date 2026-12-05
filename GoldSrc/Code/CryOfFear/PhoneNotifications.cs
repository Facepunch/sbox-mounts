namespace GoldSrc.CryOfFear;

/// <summary>Low-battery warnings continue while the phone is stowed in a player's inventory.</summary>
public sealed class PhoneNotifications : GameObjectSystem<PhoneNotifications>
{
	TimeUntil _nextCheck;

	public PhoneNotifications( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, Update, "CryOfFear.PhoneNotifications" );
	}

	internal static IEnumerable<MobilePhone> GetPhones( Scene scene ) =>
		scene.GetAllComponents<BaseInventoryComponent>().SelectMany( inventory => inventory.Items ).OfType<MobilePhone>();

	void Update()
	{
		if ( !Networking.IsHost || _nextCheck > 0 ) return;
		_nextCheck = 0.15f;
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is not CryOfFearMount { IsMounted: true } ) return;

		foreach ( var phone in GetPhones( Scene ) )
			phone.UpdateLowBatteryWarning();
	}
}
