namespace Source1.Csgo.Prefabs;

internal static class Equipment
{
	public static bool IsGrenade( string name ) => name is "weapon_hegrenade" or "weapon_flashbang" or "weapon_smokegrenade" or "weapon_molotov" or "weapon_incgrenade" or "weapon_decoy"
		or "weapon_firebomb" or "weapon_diversion" or "weapon_frag_grenade" or "weapon_snowball" or "weapon_tagrenade";
	public static bool IsSupported( string name ) => IsGrenade( name ) || name is "weapon_knife" or "weapon_knife_t" or "weapon_knife_ghost" or "weapon_knifegg" or "weapon_c4" or "weapon_taser" or "weapon_healthshot" or "weapon_axe" or "weapon_hammer" or "weapon_spanner" or "weapon_fists" or "weapon_shield" or "weapon_bumpmine" or "weapon_breachcharge";

	public static IEnumerable<EntityDefinition> Build( SourceModelWeaponData data, float throwSpeed )
	{
		var name = data.ClassName["weapon_".Length..];
		return name switch
		{
			"knife" or "knife_t" => Set<Css.Knife>( WeaponBucket.Melee, name == "knife" ? "CT Knife" : "T Knife", "knife", w => w.UsesAmmo = false ),
			"knife_ghost" => Set<Css.Knife>( WeaponBucket.Melee, "Spectral Shiv", WeaponHolds.Knife, w => w.DamageCharacters = false ),
			"knifegg" => Set<Css.Knife>( WeaponBucket.Melee, "Gold Knife", "knife", w => w.UsesAmmo = false ),
			"hegrenade" => Grenade( "HE Grenade", Projectile.Kinds.HeGrenade ),
			"flashbang" => Grenade( "Flashbang", Projectile.Kinds.Flashbang ),
			"decoy" => Grenade( "Decoy Grenade", Projectile.Kinds.CsgoDecoy ),
			"molotov" => Grenade( "Molotov", Projectile.Kinds.CsgoMolotov ),
			"incgrenade" => Grenade( "Incendiary Grenade", Projectile.Kinds.CsgoIncendiary ),
			"smokegrenade" => Grenade( "Smoke Grenade", Projectile.Kinds.SmokeGrenade ),
			"firebomb" => Grenade( "Fire Bomb", Projectile.Kinds.CsgoMolotov ),
			"diversion" => Grenade( "Diversion Device", Projectile.Kinds.CsgoDecoy ),
			"tagrenade" => Grenade( "Tactical Awareness Grenade", Projectile.Kinds.CsgoSensor ),
			"snowball" => Grenade( "Snowball", Projectile.Kinds.CsgoSnowball, "models/weapons/w_snowball.mdl", data.PlayerDamage ),
			"frag_grenade" => Grenade( "Frag Grenade", Projectile.Kinds.HeGrenade ),
			"c4" => Set<Css.C4>( WeaponBucket.Explosive, "C4", WeaponHolds.Item, w => w.UsesAmmo = w.UsableByNpcs = false ),
			"axe" or "hammer" or "spanner" => Set<MeleeTool>( WeaponBucket.Melee, char.ToUpperInvariant( name[0] ) + name[1..], "knife", w =>
			{
				w.Damage = data.PlayerDamage ?? w.Damage;
				w.Range = 48;
			} ),
			"fists" => Set<Fists>( WeaponBucket.Melee, "Bare Hands", WeaponHolds.Fists, w => w.Range = 48 ),
			"shield" => Set<RiotShield>( WeaponBucket.Equipment, "Riot Shield", WeaponHolds.Item, w => w.Range = 48 ),
			"bumpmine" or "breachcharge" => Set<Deployable>( WeaponBucket.Equipment, name == "bumpmine" ? "Bump Mine" : "Breach Charge", WeaponHolds.Item, w =>
			{
				w.Remote = name == "breachcharge";
				w.PlacedModel = data.DroppedModel;
				w.ThrowSpeed = throwSpeed;
				w.BlastDamage = data.PlayerDamage.GetValueOrDefault();
				w.BlastRadius = data.Range.GetValueOrDefault();
				w.UsesAmmo = true;
				w.UsableByNpcs = false;
			} ),
			"healthshot" => Set<Healthshot>( WeaponBucket.Equipment, "Medi-Shot", WeaponHolds.Item, w => w.UsesAmmo = w.UsableByNpcs = false ),
			"taser" => Set<BulletWeapon>( WeaponBucket.Equipment, "Zeus x27", "pistol", w => w.PrimaryAutomatic = false ),
			_ => []
		};

		IEnumerable<EntityDefinition> Grenade( string title, Projectile.Kinds kind, string model = null, float? damage = null ) =>
			Set<Css.GrenadeWeapon>( WeaponBucket.Explosive, title, "throwable", w =>
			{
				w.Kind = kind;
				if ( damage.HasValue ) w.ProjectileDamage = damage.Value;
				w.ProjectileModel = model ?? data.WorldModel[..^4] + "_thrown.mdl";
				w.PrimaryAutomatic = false;
				w.UsesClips = false;
				w.StartingAmmo = 1;
			} );

		IEnumerable<EntityDefinition> Set<T>( WeaponBucket bucket, string title, string hold, System.Action<T> configure ) where T : Weapon, new() =>
			EntityPrefab.WeaponSet<T>( "csgo", bucket, name, title, data.WorldModel, data.ViewModel, w =>
			{
				w.DisplayName = $"CS:GO {title}";
				w.HoldType = hold;
				configure( w );
			} );
	}
}
