namespace IWEngine.ModernWarfare2;

// A gun, a pistol and grenades, on the host
public sealed partial class Match
{
	const int MainSlot = 0, PistolSlot = 1, GrenadeSlot = 2, SpecialSlot = 3, ItemSlot = 4, MostLoot = 32;

	/// <summary>What everyone had before the match, to give back after it.</summary>
	readonly Dictionary<Guid, List<Thing>> _stash = [];
	readonly record struct Thing( string Prefab, int Slot, bool Held, BaseAmmoResource Ammo, int Spare, string Gun, int Camo );

	static BaseInventoryComponent BagOf( PlayerController player ) => player.GetComponent<BaseInventoryComponent>();
	static int SpareAmmo( PlayerController player, Held gun ) => gun.IsValid() && gun.PrimaryAmmoType is { } ammo && BagOf( player ) is { } bag ? bag.GetAmmo( ammo ) : 0;
	void Arm( PlayerController player, Entry entry )
	{
		if ( BagOf( player ) is not { } bag ) return;
		if ( ClassicRules )
		{
			Stash( player, bag, entry );
			foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
		}
		var id = IdOf( player );
		var kit = Permitted( KitOf( id ) );
		// The class of whoever killed them, once
		if ( entry.Copies != Guid.Empty && Kits.GetValueOrDefault( entry.Copies ) is { } other ) kit = Kit.Read( other ) with { Streaks = kit.Streaks };
		entry.Copies = Guid.Empty;
		kit = WithDeath( id, kit );
		Kits[id] = kit.Text;
		if ( kit.Death == Perks.Painkiller )
		{
			entry.Sobers = PainkillerTime;
			TellDrug( id );
		}
		bool plenty = kit.Pros.Contains( Perks.ExtraAmmo );
		int? spareFor( string name ) => plenty || Mount?.GetGun( name )?.Weapon is not { } weapon ? null : Math.Max( weapon.ClipSize, weapon.StartAmmo - weapon.ClipSize );
		var thrown = GiveGrenades( player, kit );
		var side = kit.One == Perks.OneManArmy ? null : Give( player, kit.SideGun, PistolSlot, spareFor( kit.SideGun ) );
		var gun = Give( player, kit.MainGun, MainSlot, spareFor( kit.MainGun ) );
		if ( gun.IsValid() )
		{
			gun.Camo = kit.Camo;
			bag.Switch( gun );
		}
		entry.Given = thrown.Concat( [side, gun] ).Where( x => x is not null ).ToArray();
	}

	/// <summary>What the keys for grenades are for, as many as a class comes with.</summary>
	static Held[] GiveGrenades( PlayerController player, Kit kit )
	{
		if ( BagOf( player ) is not { } bag ) return [];
		Held thrown( string name, int slot, int count )
		{
			if ( name is null ) return null;
			var some = bag.Items.OfType<Held>().FirstOrDefault( x => x.GunName == name ) ?? Give( player, name, slot );
			if ( some?.PrimaryAmmoType is { } ammo ) bag.SetAmmo( ammo, count );
			return some;
		}
		return [thrown( Perks.GunOf( kit.Gear ), GrenadeSlot, 1 ), thrown( kit.SpecialGun, SpecialSlot, kit.Special.StartsWith( "smoke" ) ? 1 : 2 )];
	}

	static Held Give( PlayerController player, string name, int slot, int? spare = null )
	{
		if ( Mount?.GetGun( name ) is not { } kind || GameObject.GetPrefab( kind.FullPrefabPath ) is not { } prefab || BagOf( player )?.Pickup( prefab, -1 ) is not Held item ) return null;
		item.Slot = slot;
		// As much as they can carry, unless it says how much
		if ( item is Gun && item.PrimaryAmmoType is { } ammo ) BagOf( player ).SetAmmo( ammo, spare ?? kind.Weapon.MaxAmmo );
		return item;
	}

	void Stash( PlayerController player, BaseInventoryComponent bag, Entry entry )
	{
		var own = bag.Items.Where( x => !entry.Given.Contains( x ) ).ToArray();
		if ( own.Length == 0 || _stash.ContainsKey( IdOf( player ) ) ) return;
		_stash[IdOf( player )] = own.Where( x => !string.IsNullOrEmpty( x.GameObject.PrefabInstanceSource ) ).Select( x =>
		{
			var ammo = (x as BaseCombatWeapon)?.PrimaryAmmoType;
			return new Thing( x.GameObject.PrefabInstanceSource, x.Slot, bag.ActiveItem == x, ammo, ammo is null ? 0 : bag.GetAmmo( ammo ), (x as Gun)?.GunName, (x as Gun)?.Camo ?? 0 );
		} ).ToList();
	}

	/// <summary>Give everyone their own things back.</summary>
	void Restore()
	{
		if ( _stash.Count == 0 ) return;
		foreach ( var player in Alive( Scene ).ToArray() )
		{
			if ( !_stash.Remove( IdOf( player ), out var things ) || BagOf( player ) is not { } bag ) continue;
			foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
			foreach ( var thing in things )
			{
				if ( GameObject.GetPrefab( thing.Prefab ) is not { } prefab || bag.Pickup( prefab, thing.Slot ) is not { } item ) continue;
				item.Slot = thing.Slot;
				if ( thing.Gun is not null ) (item as Gun)?.TurnInto( thing.Gun, thing.Camo );
				if ( thing.Ammo is not null ) bag.SetAmmo( thing.Ammo, thing.Spare );
				if ( thing.Held ) bag.Switch( item );
			}
		}
	}

	/// <summary>Take away what nobody could have in the game.</summary>
	static void Tidy( PlayerController player )
	{
		if ( BagOf( player ) is not { } bag ) return;
		foreach ( var item in bag.Items.Where( x => x is not Held ).ToArray() ) bag.Remove( item );
	}

	// What the dead leave behind

	void Leave( Vector3 at, string gun, int camo = 0, Guid from = default )
	{
		if ( gun is not null ) Loot.Drop( Scene, at, gun, camo, from );
		foreach ( var old in Scene.GetAllComponents<Loot>().OrderByDescending( x => (float)x.Age ).Take( Math.Max( 0, Scene.GetAllComponents<Loot>().Count() - MostLoot ) ).ToArray() ) old.GameObject.Destroy();
	}

	/// <summary>Walking over something is enough to get ammo for a gun that one has already.</summary>
	void TendLoot()
	{
		foreach ( var loot in Scene.GetAllComponents<Loot>().ToArray() )
		{
			if ( loot.IsGone ) continue;
			foreach ( var player in Alive( Scene ) )
			{
				if ( player.WorldPosition.Distance( loot.WorldPosition ) > Loot.Reach ) continue;
				if ( Mount?.GetGun( loot.Thing ) is not { } kind || BagOf( player )?.Items.OfType<Gun>().FirstOrDefault( x => x.GunName == loot.Thing ) is not { PrimaryAmmoType: { } ammo } own || BagOf( player ).GetAmmo( ammo ) >= kind.Weapon.MaxAmmo ) continue;
				BagOf( player ).SetAmmo( ammo, Math.Min( kind.Weapon.MaxAmmo, SpareAmmo( player, own ) + kind.Weapon.ClipSize ) );
				loot.Take( player );
				break;
			}
		}
	}

	/// <summary>The gun that someone could pick up where they stand.</summary>
	Loot LootOf( PlayerController player ) => Scene.GetAllComponents<Loot>().Where( x => !x.IsGone && x.WorldPosition.Distance( player.WorldPosition ) < Loot.GunReach && BagOf( player )?.Items.OfType<Gun>().All( y => y.GunName != x.Thing ) == true )
		.MinBy( x => x.WorldPosition.Distance( player.WorldPosition ) );

	/// <summary>Swap the gun in the hands for one on the ground.</summary>
	[Rpc.Host]
	static void PickUp( PlayerController player, Loot loot )
	{
		if ( Current is not { Phase: MatchPhase.Play } || IsDown( player ) || !player.IsValid() || !loot.IsValid() || loot.IsGone || Rpc.Caller != player.Network.Owner || BagOf( player ) is not { } bag || Mount?.GetGun( loot.Thing ) is not { } kind || loot.WorldPosition.Distance( player.WorldPosition ) > Loot.GunReach + 60 ) return;
		// Everyone has two guns, whatever they are
		var guns = bag.Items.OfType<Gun>().Where( x => x.Slot is MainSlot or PistolSlot ).ToArray();
		int slot = guns.All( x => x.Slot != MainSlot ) ? MainSlot : PistolSlot;
		var old = guns.Length < 2 ? null : guns.FirstOrDefault( x => x == bag.ActiveItem ) ?? guns[0];
		if ( old.IsValid() )
		{
			slot = old.Slot;
			Loot.Drop( player.Scene, player.WorldPosition, old.GunName, old.Camo );
			bag.Remove( old );
		}
		loot.Take( player );
		Current.Took( IdOf( player ), loot );
		if ( Give( player, loot.Thing, slot, kind.Launches ? 0 : kind.Weapon.ClipSize * 2 ) is not { } gun ) return;
		gun.Camo = loot.Camo;
		bag.Switch( gun );
	}
}
