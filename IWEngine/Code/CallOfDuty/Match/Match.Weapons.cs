namespace IWEngine.CallOfDuty;

// A gun, a pistol and grenades, on the host
public sealed partial class Match
{
	const int MainSlot = 0, SecondSlot = 1, PistolSlot = 2, GrenadeSlot = 3, SmokeSlot = 4, SatchelSlot = 5, GlassesSlot = 6, MostGuns = 2, MostLoot = 32;

	/// <summary>What everyone had before the match, to give back after it.</summary>
	readonly Dictionary<Guid, List<Thing>> _stash = [];
	readonly record struct Thing( string Prefab, int Slot, bool Held, BaseAmmoResource Ammo, int Spare );

	static BaseInventoryComponent BagOf( PlayerController player ) => player.GetComponent<BaseInventoryComponent>();
	static int SpareAmmo( PlayerController player, Held gun ) => gun.IsValid() && gun.PrimaryAmmoType is { } ammo && BagOf( player ) is { } bag ? bag.GetAmmo( ammo ) : 0;
	static bool IsMain( Held item ) => item is Gun { Kind.Weapon: { IsPistol: false, IsSpotter: false } };

	/// <summary>The gun that someone starts with.</summary>
	string ChoiceOf( Guid id, string nation )
	{
		var all = GunKind.ChoicesOf( nation );
		return all[Math.Clamp( GunWishes.GetValueOrDefault( id ), 0, all.Length - 1 )];
	}

	void Arm( PlayerController player, Entry entry )
	{
		if ( BagOf( player ) is not { } bag ) return;
		if ( ClassicRules )
		{
			Stash( player, bag, entry );
			foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
		}
		var id = IdOf( player );
		var nation = NationOf( id );
		var main = ChoiceOf( id, nation );
		var thrown = Give( player, GunKind.GrenadeOf( nation ), GrenadeSlot );
		if ( thrown?.PrimaryAmmoType is { } grenades ) bag.SetAmmo( grenades, GunKind.GrenadesWith( main ) );
		var pistol = Give( player, GunKind.PistolOf( nation ), PistolSlot );
		var gun = Give( player, main, MainSlot );
		var more = Expansion.IsOn ? ArmByRank( player, entry, RankOf( id ), thrown, pistol, gun ) : [];
		if ( gun.IsValid() ) bag.Switch( gun );
		entry.Given = more.Append( thrown ).Append( pistol ).Append( gun ).Where( x => x is not null ).ToArray();
	}

	static Held Give( PlayerController player, string name, int slot, int? spare = null )
	{
		if ( Mount?.GetGun( name ) is not { } kind || GameObject.GetPrefab( kind.FullPrefabPath ) is not { } prefab || BagOf( player )?.Pickup( prefab, -1 ) is not Held item ) return null;
		item.Slot = slot;
		// Everyone starts with as much as they can carry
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
			return new Thing( x.GameObject.PrefabInstanceSource, x.Slot, bag.ActiveItem == x, ammo, ammo is null ? 0 : bag.GetAmmo( ammo ) );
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

	void Leave( Vector3 at, string gun )
	{
		Loot.Drop( Scene, at, Loot.Health );
		if ( gun is not null ) Loot.Drop( Scene, at + Vector3.Random.WithZ( 0 ) * 24, gun );
		var dropped = Scene.GetAllComponents<Loot>().Where( x => !x.IsPlaced ).ToArray();
		foreach ( var old in dropped.OrderByDescending( x => (float)x.Age ).Take( Math.Max( 0, dropped.Length - MostLoot ) ) ) old.GameObject.Destroy();
	}

	/// <summary>Seconds until a gun that lies around in the map is back.</summary>
	const float PlacedWait = 30;
	readonly Dictionary<int, (Loot Thing, TimeSince Gone)> _placed = [];

	/// <summary>Put out the guns that the map has lying around.</summary>
	void TendPlaced()
	{
		if ( !ClassicRules || Map?.Guns is not { } guns ) return;
		for ( int i = 0; i < guns.Length; i++ )
		{
			if ( _placed.TryGetValue( i, out var last ) && last.Thing.IsValid() )
			{
				_placed[i] = (last.Thing, 0);
				continue;
			}
			if ( last.Thing is not null && last.Gone < PlacedWait || Mount?.GetGun( guns[i].Gun ) is null ) continue;
			_placed[i] = (Loot.Place( Scene, guns[i].At, guns[i].Gun ), 0);
		}
	}

	/// <summary>Walking over something is enough to be healed, or to get ammo for a gun that one has already.</summary>
	void TendLoot()
	{
		foreach ( var loot in Scene.GetAllComponents<Loot>().ToArray() )
		{
			if ( loot.IsGone ) continue;
			foreach ( var player in Alive( Scene ) )
			{
				if ( player.WorldPosition.Distance( loot.WorldPosition ) > Loot.Reach ) continue;
				if ( loot.Thing == Loot.Health )
				{
					if ( PlayerHealth.Of( player ) is not { } health || health.Now >= health.Most ) continue;
					health.SetNow( MathF.Min( health.Most, health.Now + Loot.Heals ) );
				}
				else if ( Mount?.GetGun( loot.Thing ) is { IsGrenade: true } thrown )
				{
					if ( !TakeThrown( player, thrown ) ) continue;
				}
				else if ( Mount?.GetGun( loot.Thing ) is not { } kind || BagOf( player )?.Items.OfType<Gun>().FirstOrDefault( x => x.GunName == loot.Thing ) is not { PrimaryAmmoType: { } ammo } own || BagOf( player ).GetAmmo( ammo ) >= kind.Weapon.MaxAmmo ) continue;
				else BagOf( player ).SetAmmo( ammo, Math.Min( kind.Weapon.MaxAmmo, SpareAmmo( player, own ) + kind.Weapon.ClipSize ) );
				loot.Take( player );
				break;
			}
		}
	}

	/// <summary>The gun that someone could pick up where they stand.</summary>
	Loot LootOf( PlayerController player ) => Scene.GetAllComponents<Loot>().Where( x => !x.IsGone && x.Thing != Loot.Health && Mount?.GetGun( x.Thing ) is { IsGrenade: false } && x.WorldPosition.Distance( player.WorldPosition ) < Loot.GunReach && BagOf( player )?.Items.OfType<Gun>().All( y => y.GunName != x.Thing ) == true )
		.MinBy( x => x.WorldPosition.Distance( player.WorldPosition ) );

	/// <summary>Swap the gun in the hands for one on the ground.</summary>
	[Rpc.Host]
	static void PickUp( PlayerController player, Loot loot )
	{
		if ( Current is not { Phase: MatchPhase.Play } || !player.IsValid() || !loot.IsValid() || loot.IsGone || Rpc.Caller != player.Network.Owner || BagOf( player ) is not { } bag || Mount?.GetGun( loot.Thing ) is not { } kind || loot.WorldPosition.Distance( player.WorldPosition ) > Loot.GunReach + 60 ) return;
		var mains = bag.Items.OfType<Gun>().Where( IsMain ).ToArray();
		int slot = kind.Weapon.IsPistol ? PistolSlot : Enumerable.Range( 0, MostGuns ).Where( x => mains.All( y => y.Slot != x ) ).DefaultIfEmpty( -1 ).First();
		var old = kind.Weapon.IsPistol ? bag.Items.OfType<Gun>().FirstOrDefault( x => x.Kind is { Weapon.IsPistol: true } ) : slot >= 0 ? null : bag.ActiveItem is Gun held && IsMain( held ) ? held : mains[0];
		if ( old.IsValid() )
		{
			slot = old.Slot;
			Loot.Drop( player.Scene, player.WorldPosition, old.GunName );
			bag.Remove( old );
		}
		loot.Take( player );
		if ( Give( player, loot.Thing, slot, kind.Launches && !kind.HasClip || kind.Weapon.IsFlamethrower ? 0 : kind.Weapon.ClipSize * 2 ) is { } gun ) bag.Switch( gun );
	}
}
