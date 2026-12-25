namespace BlackOps2;

/// <summary>The knives of the game, from worst to best.</summary>
public enum Blade { Knife, Bowie, Knuckles }

// Two guns and a knife, on the host
public sealed partial class ZombiesMode
{
	const string StartingGun = "m1911_zm", UpgradedEnd = "_upgraded_zm", LauncherEnd = "_gl_upgraded_zm";
	const int MostGuns = 2, MostGunsWithPerk = 3;
	/// <summary>Sandbox gives those who come back their weapons a moment after they do.</summary>
	const float LoadoutTime = 0.5f;
	const int UpgradedAmmoCost = 4500;

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Blades { get; set; } = new();

	/// <summary>What everyone had before the first round, to give back after the last one.</summary>
	readonly Dictionary<Guid, List<Thing>> _stash = [];

	/// <param name="Spare">Ammo that isn't in it.</param>
	readonly record struct Thing( string Prefab, int Slot, bool Held, BaseAmmoResource Ammo, int Spare );

	/// <summary>Whether players are held to what the original game lets them carry and do.</summary>
	internal static bool Restricts => ClassicRules && Current is { Phase: not RoundPhase.Off };

	static int MostGunsOf( PlayerController player ) => Has( player, Perk.MuleKick ) ? MostGunsWithPerk : MostGuns;

	internal static string NameOf( Blade blade ) => blade switch { Blade.Bowie => "bowie_knife_zm", Blade.Knuckles => "tazer_knuckles_zm", _ => "knife_zm" };
	internal GunKind BladeOf( PlayerController player ) => Mount?.GetBlade( NameOf( (Blade)Blades.GetValueOrDefault( IdOf( player ) ) ) );

	static BaseInventoryComponent BagOf( PlayerController player ) => player.GetComponent<BaseInventoryComponent>();
	static IEnumerable<Gun> GunsOf( PlayerController player ) => BagOf( player )?.Items.OfType<Gun>() ?? [];
	static bool IsUpgraded( Gun gun ) => gun.GunName?.EndsWith( UpgradedEnd ) == true;
	/// <summary>The gun that this one is, or was before it got upgraded.</summary>
	static string PlainName( Gun gun ) => gun.GunName?.Replace( LauncherEnd, "_zm" ).Replace( UpgradedEnd, "_zm" ) ?? "";
	/// <summary>The gun with this name that a player has, upgraded or not.</summary>
	static Gun FindGun( PlayerController player, string name ) => GunsOf( player ).FirstOrDefault( x => PlainName( x ) == name );
	static int SpareAmmo( PlayerController player, Gun gun ) => gun.PrimaryAmmoType is { } ammo ? BagOf( player ).GetAmmo( ammo ) : 0;

	/// <summary>Start with nothing but a pistol, whatever there was before.</summary>
	void Arm( PlayerController player, Health state )
	{
		state.Armed = true;
		if ( BagOf( player ) is not { } bag ) return;
		if ( ClassicRules )
		{
			Strip( player, bag );
			state.Guns.Clear();
		}
		// Those who keep their things get one as well
		if ( FindGun( player, StartingGun ) is null ) Give( player, StartingGun );
	}

	void Strip( PlayerController player, BaseInventoryComponent bag )
	{
		Stash( player, bag );
		foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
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
		if ( bag.Items.Any( x => x is not Gun ) ) Stash( player, bag );
		foreach ( var item in bag.Items.ToArray() )
			if ( item is not Gun ) bag.Remove( item );

		var guns = GunsOf( player ).ToArray();
		state.Guns.RemoveAll( x => !x.IsValid() || !guns.Contains( x ) );
		foreach ( var gun in guns )
		{
			if ( state.Guns.Contains( gun ) ) continue;
			while ( state.Guns.Count >= MostGunsOf( player ) ) Discard( bag, state, state.Guns.Contains( state.Held ) ? state.Held : state.Guns[0] );
			gun.Slot = Enumerable.Range( 0, MostGunsWithPerk ).First( x => state.Guns.All( y => y.Slot != x ) );
			state.Guns.Add( gun );
			FillNew( bag, gun );
			bag.Switch( gun );
		}
		// Without the perk the last one goes
		while ( state.Guns.Count > MostGunsOf( player ) ) Discard( bag, state, state.Guns.MaxBy( x => x.Slot ) );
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

	static void Refill( PlayerController player, Gun gun )
	{
		if ( gun.PrimaryAmmoType is { } ammo ) BagOf( player )?.SetAmmo( ammo, ammo.MaxReserve );
	}

	/// <summary>Give someone a gun and put it in their hands.</summary>
	static Gun Give( PlayerController player, string gun )
	{
		if ( Mount?.GetGun( gun ) is not { } kind || GameObject.GetPrefab( $"mount://{GameMount.Id}/{kind.PrefabPath}" ) is not { } prefab || BagOf( player ) is not { } bag ) return null;
		if ( bag.Pickup( prefab, -1 ) is not Gun item ) return null;
		FillNew( bag, item );
		bag.Switch( item );
		return item;
	}

	/// <summary>What a gun turns into, or null. One of them gets a grenade launcher as well, and is called after that.</summary>
	static string UpgradeOf( Gun gun ) => gun.GunName is { } name && !name.EndsWith( UpgradedEnd ) && name.EndsWith( "_zm" )
		? new[] { UpgradedEnd, LauncherEnd }.Select( x => name[..^3] + x ).FirstOrDefault( x => Mount?.GetGun( x ) is not null ) : null;

	static bool Upgrade( PlayerController player )
	{
		var bag = BagOf( player );
		if ( bag?.ActiveItem is not Gun gun || UpgradeOf( gun ) is not { } better ) return false;
		bag.Remove( gun );
		return Give( player, better ) is not null;
	}

	/// <summary>A gun that a player doesn't have yet, or null.</summary>
	internal string PickPrize( PlayerController player )
	{
		var names = GunsOf( player ).Select( PlainName ).ToHashSet();
		var choices = Mount.Guns.Where( x => !x.Upgraded && x.Weapon.Name != StartingGun && !names.Contains( x.Weapon.Name ) ).Select( x => x.Weapon.Name ).ToList();
		if ( Restricts && Mount.Monkey is not null && CountOf( player, Throwable.Monkey ) == 0 ) choices.Add( MonkeyPrize );
		return choices.Count == 0 ? null : Game.Random.FromList( choices );
	}

	/// <summary>Hand over what the mystery box came up with.</summary>
	internal bool TakePrize( PlayerController player, string gun )
	{
		if ( gun != MonkeyPrize ) return Give( player, gun ) is not null;
		GiveAll( player, Throwable.Monkey );
		return true;
	}

	internal static string MonkeyPrize => Throwables.NameOf( Throwable.Monkey );

	internal bool HasGunOf( PlayerController player, MachineKind kind ) => kind.Gun is not null && FindGun( player, kind.Gun ) is not null;

	/// <summary>Sell a gun from the wall, or ammo to those who have it.</summary>
	static bool SellGun( PlayerController player, string gun )
	{
		if ( FindGun( player, gun ) is not { } own ) return Give( player, gun ) is not null;
		Refill( player, own );
		return true;
	}

	void SellBlade( PlayerController player, Blade blade )
	{
		Blades[IdOf( player )] = (int)blade;
		if ( player.Network.Owner is { } owner && owner != Connection.Local )
			using ( Rpc.FilterInclude( owner ) ) ShowBlade( (int)blade );
		else ShowOff( blade );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowBlade( int blade ) => Current?.ShowOff( (Blade)blade );

	void ShowOff( Blade blade )
	{
		if ( blade != Blade.Knife && Mount?.GetBlade( blade == Blade.Bowie ? "zombie_bowie_flourish" : "zombie_tazer_flourish" ) is { } show && Me is { } me && BagOf( me )?.ActiveItem is Gun gun ) gun.Flourish( show );
	}
}
