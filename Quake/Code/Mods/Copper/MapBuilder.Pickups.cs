namespace Quake;

partial class MapBuilder
{
	private void AddCopperBackpack( GameObject world, BSP.Entity entity )
	{
		bool big = (entity.SpawnFlags & 1) != 0;
		var pack = AddCopperPickup<Mods.Copper.Backpack>( world, entity, GruntPrefab.BackpackModel );
		if ( !pack.IsValid() ) return;
		pack.GetComponent<ModelRenderer>().MaterialGroup = big ? "Skin 2" : "Skin 1";
		pack.DisplayName = big ? "Big backpack" : "Backpack";
		pack.Big = big;
		pack.Pools = Ammo.Types.Select( ammo => GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/{ammo.Pool}" ) ).ToArray();
		pack.AmmoSound = Host.AssetPath( PakDir, "sound/items/pack.wav", "vsnd" );
		pack.ArmorSound = Host.AssetPath( PakDir, "sound/items/patch.wav", "vsnd" );
	}

	private void AddCopperSigil( GameObject world, BSP.Entity entity )
	{
		int flags = entity.SpawnFlags;
		if ( flags == 0 ) return;
		int episode = System.Numerics.BitOperations.Log2( (uint)(flags & 15) ) + 1;
		bool namedRune = (flags & 15) != 0;
		var model = namedRune ? $"progs/end{episode}.mdl" : entity.GetString( "model" ) ?? "progs/end1.mdl";
		var sigil = AddCopperPickup<Mods.Copper.Sigil>( world, entity, model );
		if ( !sigil.IsValid() ) return;
		sigil.GetComponent<BoxCollider>().Center = Vector3.Up * 4;
		sigil.Suspended = (flags & 16) != 0;
		sigil.DisplayName = "Rune";
		sigil.Progress = runes;
		sigil.ProgressFlags = namedRune ? 1 << (episode - 1) : entity.GetInt( "svflags" );
		if ( sigil.ProgressFlags == 0 ) sigil.ProgressFlags = 16;
		var magic = episode switch { 1 => "Earth", 2 => "Black", 3 => "Hell", _ => "Elder" };
		sigil.Message = entity.GetString( "message" ) ?? (namedRune ? $"You got the rune\n of {magic} Magic!" : "You got the rune!");
		var sound = entity.GetString( "noise" ) ?? "misc/runekey.wav";
		sigil.Sound = Host.AssetPath( PakDir, $"sound/{sound}", "vsnd" );
	}

	private void AddCopperKey( GameObject world, BSP.Entity entity, int theme )
	{
		bool gold = entity.TypeName == "item_key2";
		string model = theme switch { 1 => "r_key", 2 => gold ? "b_g_key" : "b_s_key", _ => "m_key" };
		var pickup = AddCopperPickup<Mods.Copper.KeyPickup>( world, entity, $"progs/{model}.mdl" );
		if ( !pickup.IsValid() ) return;
		pickup.GetComponent<BoxCollider>().Center = Vector3.Up * 4;
		if ( theme != 2 ) pickup.GetComponent<ModelRenderer>().MaterialGroup = gold ? "Skin 1" : "Skin 0";
		pickup.DisplayName = gold ? "Gold key" : "Silver key";
		pickup.Key = gold ? KeyRing.KeyColor.Gold : KeyRing.KeyColor.Silver;
		pickup.Ledger = copperDifficulty.Keys;
	}

	private bool AddCopperArtifact( GameObject world, BSP.Entity entity, ArtifactItem item )
	{
		if ( item.Kind is not (Artifact.Biosuit or Artifact.QuadDamage or Artifact.Ring or Artifact.Pentagram) ) return false;
		string asset = item.Kind switch { Artifact.Pentagram => "progs/invul.mdl", Artifact.Ring => "progs/invis.mdl", _ => item.Model };
		var pickup = AddCopperPickup<Mods.Copper.ArtifactPickup>( world, entity, asset );
		if ( !pickup.IsValid() ) return false;
		pickup.GetComponent<BoxCollider>().Center = Vector3.Up * (item.Kind == Artifact.Biosuit ? 20 : 4);
		pickup.DisplayName = item.Title;
		pickup.Kind = item.Kind;
		string Sound( string name ) => Host.AssetPath( PakDir, $"sound/{name}.wav", "vsnd" );
		pickup.PickupSound = Sound( item.Pickup );
		pickup.WarningSound = Sound( item.Warning );
		if ( item.Hit is not null ) pickup.EffectSound = Sound( item.Hit );
		if ( item.Kind == Artifact.Ring ) pickup.EyesPath = Host.AssetPath( PakDir, "progs/eyes.mdl", "vmdl" );
		if ( deathmatch ) pickup.Wait = item.Kind is Artifact.Ring or Artifact.Pentagram ? 300 : 60;
		return true;
	}

	private void AddCopperArmor( GameObject world, BSP.Entity entity )
	{
		var suit = AddCopperPickup<Mods.Copper.ArmorSuit>( world, entity, ArmorGrades.Model );
		if ( !suit.IsValid() ) return;
		suit.Grade = entity.TypeName switch { "item_armorInv" => Armor.Tier.Red, "item_armor2" => Armor.Tier.Yellow, _ => Armor.Tier.Green };
		suit.GetComponent<ModelRenderer>().MaterialGroup = $"Skin {(int)suit.Grade}";
		suit.DisplayName = $"{suit.Grade} armor";
		suit.Sound = Host.AssetPath( PakDir, "sound/items/armor1.wav", "vsnd" );
		if ( deathmatch ) suit.Wait = 20;
	}

	private void AddCopperHealth( GameObject world, BSP.Entity entity )
	{
		int flags = entity.SpawnFlags;
		bool mega = (flags & 2) != 0;
		int amount = (flags & 1) != 0 ? 15 : mega ? 100 : 25;
		var pickup = AddCopperPickup<Mods.Copper.HealthBox>( world, entity, $"progs/m_h{amount}.mdl" );
		if ( !pickup.IsValid() ) return;
		pickup.WorldPosition += new Vector3( 16, 16, 0 );
		pickup.DisplayName = mega ? "Megahealth" : "Health";
		pickup.Amount = amount;
		pickup.Overheal = mega;
		pickup.Deathmatch = deathmatch;
		pickup.Sound = Host.AssetPath( PakDir, amount == 25 ? "sound/items/health1.wav" : "sound/items/r_item1.wav", "vsnd" );
		if ( deathmatch ) pickup.Wait = 20;
	}

	private bool AddCopperWeapon( GameObject world, BSP.Entity entity, Gun gun )
	{
		if ( gun.Ammo is null || System.Array.IndexOf( Gun.Types, gun ) >= 8 ) return false;
		var prefab = Host.WeaponPath( PakDir, gun );
		var pool = GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/ammo/{gun.Ammo}.ammo" );
		if ( prefab is null || pool is null ) return false;
		var pickup = AddCopperPickup<Mods.Copper.WeaponPickup>( world, entity, gun == Gun.Shotgun ? "progs/g_shotgn.mdl" : gun.WorldModel );
		if ( !pickup.IsValid() ) return false;
		pickup.DisplayName = gun.Title;
		pickup.Prefab = prefab;
		pickup.Pool = pool;
		pickup.Amount = gun.Name switch { "shotgun" => 5, "supershotgun" => 10, "lightning" => 12, _ => gun.Rounds };
		pickup.Deathmatch = deathmatch;
		if ( deathmatch ) pickup.Wait = 30;
		pickup.Sound = Host.AssetPath( PakDir, "sound/weapons/pkup.wav", "vsnd" );
		return true;
	}

	private bool AddCopperAmmo( GameObject world, BSP.Entity entity, Ammo ammo, bool large )
	{
		var model = ammo.Box switch { "shell" => "shell", "nail" => "nails", "rock" => "rock", "batt" => "cells", _ => null };
		if ( model is null || GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/{ammo.Pool}" ) is not { } pool ) return false;
		var pickup = AddCopperPickup<Mods.Copper.AmmoBox>( world, entity, $"progs/m_{model}{(large ? 2 : 1)}.mdl" );
		if ( !pickup.IsValid() ) return false;
		pickup.WorldPosition += new Vector3( 16, 16, 0 );
		pickup.DisplayName = ammo.Title;
		pickup.Pool = pool;
		pickup.Amount = (ammo.Box == "rock" ? 4 : ammo.Small) * (large ? 2 : 1);
		if ( deathmatch ) pickup.Wait = 30;
		pickup.Sound = Host.AssetPath( PakDir, "sound/weapons/lock4.wav", "vsnd" );
		return true;
	}

	private T AddCopperPickup<T>( GameObject world, BSP.Entity entity, string asset ) where T : Mods.Copper.MapPickup, new()
	{
		var path = Host.AssetPath( PakDir, asset, "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return null;
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		BoxPickupPrefab.AddTrigger( go, Vector3.Up * 28 );
		var pickup = go.AddComponent<T>();
		go.AddComponent<TouchSupply>();
		pickup.Suspended = (entity.SpawnFlags & 4) != 0;
		pickup.Wait = entity.GetFloat( "wait" );
		pickup.Count = entity.GetInt( "count" );
		pickup.Cooperative = mode == MatchMode.Cooperative;
		pickup.RegeneratesOnUse = entity.GetString( "use" ) == "SUB_regen";
		pickup.StartsHidden = !pickup.RegeneratesOnUse && entity.TargetName is { Length: > 0 } name && copperItemTriggers.Contains( name );
		pickup.RespawnSound = Host.AssetPath( PakDir, !string.IsNullOrEmpty( entity.TargetName ) && !pickup.RegeneratesOnUse
			? "sound/misc/r_tele1.wav" : "sound/items/itembk2.wav", "vsnd" );
		Wire( entity, action => pickup.OnPickup = action );
		RegisterInput( entity.TargetName, pickup, nameof( pickup.Activate ) );
		RegisterRemoval( entity.TargetName, pickup );
		return pickup;
	}
}
