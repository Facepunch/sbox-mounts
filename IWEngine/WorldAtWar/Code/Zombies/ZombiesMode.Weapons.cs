namespace WorldAtWar;

// Two guns, a knife and grenades, on the host
public sealed partial class ZombiesMode
{
	const string StartingGun = "zombie_colt", UpgradedEnd = "_upgraded", Grenades = "stielhandgranate", Mines = "mine_bouncing_betty", Monkeys = "zombie_cymbal_monkey";
	const int MostGuns = 2, PistolSlot = 2, FirstGearSlot = 3, MostGrenades = 4, MostMines = 2, MostMonkeys = 3;
	/// <summary>Sandbox gives those who come back their weapons a moment after they do.</summary>
	const float LoadoutTime = 0.5f;

	/// <summary>What everyone had before the first round, to give back after the last one.</summary>
	readonly Dictionary<Guid, List<Thing>> _stash = [];

	/// <param name="Spare">Ammo that isn't in it.</param>
	readonly record struct Thing( string Prefab, int Slot, bool Held, BaseAmmoResource Ammo, int Spare );

	static BaseInventoryComponent BagOf( PlayerController player ) => player.GetComponent<BaseInventoryComponent>();
	static IEnumerable<Gun> GunsOf( PlayerController player ) => BagOf( player )?.Items.OfType<Gun>() ?? [];
	static T FindItem<T>( PlayerController player, string name ) where T : Held => BagOf( player )?.Items.OfType<T>().FirstOrDefault( x => x.GunName == name );
	static string PlainName( string gun ) => gun?.EndsWith( UpgradedEnd ) == true ? gun[..^UpgradedEnd.Length] : gun ?? "";
	/// <summary>The gun with this name that a player has, upgraded or not.</summary>
	static Gun FindGun( PlayerController player, string name ) => GunsOf( player ).FirstOrDefault( x => PlainName( x.GunName ) == name );
	static int SpareAmmo( PlayerController player, Held gun ) => gun.IsValid() && gun.PrimaryAmmoType is { } ammo ? BagOf( player ).GetAmmo( ammo ) : 0;
	static int MostOf( string gear ) => gear switch { Mines => MostMines, Monkeys => MostMonkeys, _ => MostGrenades };

	/// <summary>The maps don't agree on the names of guns, and this mount has each of them once.</summary>
	internal static string NameOf( string gun )
	{
		if ( gun is null || Mount is not { } mount ) return null;
		var plain = gun.Replace( "_bipod", "" ).Replace( "_grip", "" ).Replace( "_zombie", "" );
		if ( plain is "m1garand_gl" or "m7_launcher" ) plain = "m7_launcher";
		return new[] { gun, $"zombie_{gun}", $"zombie_{plain}", $"{plain}_zombie", plain }.FirstOrDefault( x => mount.GetGun( x ) is not null );
	}

	/// <summary>Start with nothing but a pistol and grenades, whatever there was before.</summary>
	void Arm( PlayerController player, Health state )
	{
		state.Armed = true;
		if ( BagOf( player ) is not { } bag ) return;
		if ( ClassicRules )
		{
			Stash( player, bag );
			foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
			state.Guns.Clear();
		}
		// Those who keep their things get these as well
		GiveGear( player, Grenades, 2 );
		if ( FindGun( player, StartingGun ) is null ) Give( player, StartingGun );
	}

	/// <summary>Remember what someone has, unless that already happened in this game.</summary>
	void Stash( PlayerController player, BaseInventoryComponent bag )
	{
		if ( _stash.ContainsKey( IdOf( player ) ) ) return;
		_stash[IdOf( player )] = bag.Items.Where( x => !string.IsNullOrEmpty( x.GameObject.PrefabInstanceSource ) ).Select( x =>
		{
			var ammo = (x as BaseCombatWeapon)?.PrimaryAmmoType;
			return new Thing( x.GameObject.PrefabInstanceSource, x.Slot, bag.ActiveItem == x, ammo, ammo is null ? 0 : bag.GetAmmo( ammo ) );
		} ).ToList();
	}

	/// <summary>Give everyone their own things back.</summary>
	void Restore()
	{
		if ( _stash.Count == 0 ) return;
		foreach ( var player in Alive( Scene ) )
		{
			if ( !_stash.Remove( IdOf( player ), out var things ) || BagOf( player ) is not { } bag ) continue;
			foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
			foreach ( var thing in things )
			{
				if ( GameObject.GetPrefab( thing.Prefab ) is not { } prefab || bag.Pickup( prefab, thing.Slot ) is not { } item ) continue;
				item.Slot = thing.Slot;
				if ( thing.Ammo is not null ) bag.SetAmmo( thing.Ammo, thing.Spare );
				if ( thing.Held ) bag.Switch( item );
			}
		}
	}

	/// <summary>Take away what nobody could have in the game. A new gun makes the one in hand go.</summary>
	void Tidy( PlayerController player, Health state )
	{
		if ( IsDown( player ) || BagOf( player ) is not { } bag ) return;
		if ( bag.Items.Any( x => x is not Held ) ) Stash( player, bag );
		foreach ( var item in bag.Items.ToArray() )
			if ( item is not Held ) bag.Remove( item );
			else if ( item is Throwable or Knife && item.Slot < FirstGearSlot ) item.Slot = FirstGearSlot + bag.Items.Count( x => x.Slot >= FirstGearSlot );

		var guns = GunsOf( player ).ToArray();
		state.Guns.RemoveAll( x => !x.IsValid() || !guns.Contains( x ) );
		foreach ( var gun in guns )
		{
			if ( state.Guns.Contains( gun ) ) continue;
			while ( state.Guns.Count >= MostGuns ) Discard( bag, state, state.Guns.Contains( state.Held ) ? state.Held : state.Guns[0] );
			gun.Slot = Enumerable.Range( 0, MostGuns ).First( x => state.Guns.All( y => y.Slot != x ) );
			state.Guns.Add( gun );
			FillNew( bag, gun );
			bag.Switch( gun );
		}
		if ( bag.ActiveItem is Gun held && state.Guns.Contains( held ) ) state.Held = held;
		else if ( bag.ActiveItem is null && state.Guns.Count > 0 && state.SinceArmed > 1 ) bag.Switch( state.Guns[0] );
	}

	static void Discard( BaseInventoryComponent bag, Health state, Gun gun )
	{
		state.Guns.Remove( gun );
		bag.Remove( gun );
	}

	/// <summary>A new gun comes with its own ammo, whatever was left of an earlier one.</summary>
	static void FillNew( BaseInventoryComponent bag, Gun gun )
	{
		if ( gun.PrimaryAmmoType is { } ammo ) bag.SetAmmo( ammo, gun.StartingAmmo );
	}

	static void Refill( PlayerController player, Held item )
	{
		if ( item.PrimaryAmmoType is { } ammo ) BagOf( player )?.SetAmmo( ammo, item is Throwable ? MostOf( item.GunName ) : ammo.MaxReserve );
	}

	static Held Pick( PlayerController player, string name ) => Mount?.GetGun( name ) is { } kind && GameObject.GetPrefab( $"mount://{GameMount.Id}/{kind.PrefabPath}" ) is { } prefab ? BagOf( player )?.Pickup( prefab, -1 ) as Held : null;

	/// <summary>Give someone a gun and put it in their hands.</summary>
	static Gun Give( PlayerController player, string gun )
	{
		if ( Pick( player, gun ) is not Gun item ) return null;
		FillNew( BagOf( player ), item );
		BagOf( player ).Switch( item );
		return item;
	}

	/// <summary>Give someone grenades or mines, without putting them in their hands.</summary>
	static bool GiveGear( PlayerController player, string gear, int count )
	{
		if ( BagOf( player ) is not { } bag ) return false;
		var active = bag.ActiveItem;
		if ( (FindItem<Throwable>( player, gear ) ?? Pick( player, gear )) is not { PrimaryAmmoType: { } ammo } ) return false;
		bag.SetAmmo( ammo, Math.Min( count, MostOf( gear ) ) );
		if ( active.IsValid() && bag.ActiveItem != active ) bag.Switch( active );
		return true;
	}

	/// <summary>Everyone who is still there gets a few more every round.</summary>
	void AwardGrenades()
	{
		foreach ( var player in Alive( Scene ).Where( x => !IsDown( x ) && HealthOf( x ).Armed ) )
		{
			int left = SpareAmmo( player, FindItem<Throwable>( player, Grenades ) );
			GiveGear( player, Grenades, left < 1 ? 2 : left < 2 ? 3 : MostGrenades );
			if ( FindItem<Throwable>( player, Mines ) is not null || _miners.Contains( IdOf( player ) ) ) GiveGear( player, Mines, MostMines );
		}
	}

	/// <summary>Those who have bought mines keep getting them.</summary>
	readonly HashSet<Guid> _miners = [];

	/// <summary>What a gun turns into, or null.</summary>
	static string UpgradeOf( Gun gun ) => gun.IsValid() && gun.GunName is { } name && !name.EndsWith( UpgradedEnd ) && Mount?.GetGun( name + UpgradedEnd ) is not null ? name + UpgradedEnd : null;

	static bool Upgrade( PlayerController player )
	{
		var bag = BagOf( player );
		if ( bag?.ActiveItem is not Gun gun || UpgradeOf( gun ) is not { } better ) return false;
		bag.Remove( gun );
		if ( Give( player, better ) is null ) return false;
		if ( Current is { IsPlaying: true } mode ) mode.Talk( player, "vox_perk_packa_get", 0.5f );
		return true;
	}

	/// <summary>What someone can get off a wall. Ammo is half the price.</summary>
	internal (string Title, int Cost, string Problem)? OfferWare( PlayerController player, string ware, int cost )
	{
		if ( NameOf( ware ) is not { } name || Mount?.GetGun( name ) is not { } kind ) return null;
		if ( kind.IsBlade ) return FindItem<Knife>( player, name ) is null ? (kind.Title, cost, null) : null;
		if ( kind.IsGear ) return SpareAmmo( player, FindItem<Throwable>( player, name ) ) >= MostOf( name ) ? null : (kind.Title, cost, null);
		if ( FindGun( player, name ) is not { } own ) return (kind.Title, cost, null);
		return own.PrimaryAmmoType is { } ammo && SpareAmmo( player, own ) >= ammo.MaxReserve ? null : ($"{kind.Title} ammo", (int)MathF.Ceiling( cost / 20f ) * 10, null);
	}

	internal bool SellWare( PlayerController player, string ware )
	{
		if ( NameOf( ware ) is not { } name || Mount?.GetGun( name ) is not { } kind ) return false;
		if ( kind.IsBlade ) return IsNew( Pick( player, name ) is not null );
		if ( kind.IsGear )
		{
			if ( name == Mines ) _miners.Add( IdOf( player ) );
			return IsNew( GiveGear( player, name, MostOf( name ) ) );
		}
		if ( FindGun( player, name ) is not { } own ) return IsNew( Give( player, name ) is not null );
		Refill( player, own );
		return true;

		bool IsNew( bool given )
		{
			if ( given ) TalkAboutGun( player, name );
			return given;
		}
	}
}
