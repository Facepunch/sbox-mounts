using System;

namespace Source1.Valve;

public sealed partial class GlobalOffensive
{
	sealed class ItemWeapon : SourceModelWeaponData
	{
		public List<float> Zoom { get; init; }
		public BulletWeapon.BurstSettings Burst { get; init; }
		public string FirstPersonFlash { get; init; }
		public int SilencerMode { get; init; }
		public bool IsRevolver { get; init; }
		public float AlternateCycle { get; init; }
		public float ThrowSpeed { get; init; }
		public float? AlternateSpread { get; init; }
		public float StandingSpread { get; init; }
		public float FiringSpread { get; init; }
		public float RecoveryTime { get; init; }
	}

	internal override string TriggerTag( string className ) => className == "func_bomb_target" ? Css.C4.SiteTag : null;
	internal override string WeaponHoldName( string name, SourceModelWeaponData script ) => name switch
	{
		"fists" => null, "elite" => "elites", "taser" => "pistol", "c4" or "healthshot" => "c4", "knife_ghost" or "knifegg" or "knife_t" or "knife" or "axe" or "hammer" or "spanner" => "knife",
		"aug" or "bizon" or "g3sg1" or "mag7" or "molotov" or "mp5sd" or "tec9" => name, "firebomb" => "molotov", "bumpmine" or "breachcharge" => "grenade",
		_ => Csgo.Prefabs.Equipment.IsGrenade( script?.ClassName ) ? "grenade" : Csgo.HumanWeaponPose.Family( script?.WeaponType )
	};

	internal override Transform? WeaponHoldAnchor( Model model )
	{
		if ( model.Bones.GetBone( "weapon_hand_R" ) is { } grip ) return grip.LocalTransform;
		// Legacy guns are authored pointing forward from their grip; legacy knives carry a separate grip pivot.
		return model.Attachments.Get( "muzzle_flash" ) is not null ? Transform.Zero : base.WeaponHoldAnchor( model )?.WithRotation( Rotation.Identity );
	}

	const string Items = "scripts/items/items_game.txt";

	private protected override bool AdditionalWeaponScript( string path ) => path.Equals( Items, StringComparison.OrdinalIgnoreCase );
	private protected override string WeaponScriptBlock( string path ) => AdditionalWeaponScript( path ) ? "items_game" : base.WeaponScriptBlock( path );

	private protected override IEnumerable<(string Path, string Hud, SourceModelWeaponData Data)> WeaponDefinitions( VmtNode root, string path, SkillConfig skill )
	{
		if ( !AdditionalWeaponScript( path ) )
		{
			foreach ( var entry in base.WeaponDefinitions( root, path, skill ) ) yield return entry;
			yield break;
		}

		if ( root?.GetBlock( "items" ) is not { } items || root.GetBlock( "prefabs" ) is not { } prefabs ) yield break;
		foreach ( var item in items.Children )
		{
			var name = item.Values.GetValueOrDefault( "name" );
			if ( name?.StartsWith( "weapon_", StringComparison.Ordinal ) != true ) continue;
			if ( item.Values.GetValueOrDefault( "baseitem" ) != "1" && !Csgo.Prefabs.Equipment.IsSupported( name ) ) continue;

			var fields = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			Read( item );
			var p = new VmtParameters( fields, name );
			var clip = p.Integer( "primary clip size", -1 );
			if ( clip <= 0 && !Csgo.Prefabs.Equipment.IsSupported( name ) ) continue;
			if ( p.String( "model_player" ) is not { } view || p.String( "model_world" ) is not { } world ) continue;
			var reserve = p.Integer( "primary reserve ammo max" );
			var throwable = Csgo.Prefabs.Equipment.IsGrenade( name );
			var data = new ItemWeapon
			{
				SilencerMode = p.Integer( "has silencer" ),
				IsRevolver = p.Boolean( "is revolver" ),
				ThrowSpeed = p.Float( "throw velocity" ),
				AlternateCycle = p.Float( "cycletime alt" ),
				AlternateSpread = p.Contains( "spread alt" ) || p.Contains( "inaccuracy stand alt" )
					? (p.Float( "spread alt", p.Float( "spread" ) ) + p.Float( "inaccuracy stand alt", p.Float( "inaccuracy stand" ) )) * 0.001f : null,
				StandingSpread = (p.Float( "spread" ) + p.Float( "inaccuracy stand" )) * 0.001f,
				FiringSpread = p.Float( "inaccuracy fire" ) * 0.001f,
				RecoveryTime = p.Float( "recovery time stand" ),
				PrimaryReserveMax = throwable ? (name == "weapon_flashbang" ? 2 : 1) : reserve,
				Zoom = Enumerable.Range( 1, Math.Clamp( p.Integer( "zoom levels" ), 0, 2 ) ).Select( i => p.Float( $"zoom fov {i}" ) ).ToList(),
				Burst = p.Boolean( "has burst mode" ) ? new( 3, p.Float( "time between burst shots" ), p.Float( "cycletime when in burst mode" ) ) : null,
				FirstPersonFlash = p.String( "muzzle_flash_effect_1st_person" ),
				ClassName = name, ViewModel = view, WorldModel = world, DroppedModel = p.String( "model_dropped" ),
				WeaponType = p.String( "weapon_type" ), ClipSize = clip, DefaultClip = throwable ? 1 : clip + reserve, PrimaryAmmo = p.String( "primary_ammo", throwable ? name : null ),
				PlayerDamage = p.Float( "damage" ), CycleTime = p.Float( "cycletime" ), Range = p.Float( "range", 8192 ),
				Bullets = p.Integer( "bullets", 1 ), FullAuto = p.Boolean( "is full auto" ), RangeModifier = p.Float( "range modifier", 1 ),
				PlayerAnimationExtension = p.String( "player_animation_extension" ), WorldMuzzleParticle = p.String( "muzzle_flash_effect_3rd_person" ),
				SeparateHandsModel = name == "weapon_knife_ghost" ? "models/weapons/v_models/arms/ghost/v_ghost_hands.mdl" : "models/weapons/ct_arms.mdl"
			};
			foreach ( var (key, value) in fields )
				if ( key.StartsWith( "sound_", StringComparison.Ordinal ) ) data.Sounds[key[6..]] = value;
			yield return ($"scripts/{name}.txt", "weapon", data);

			void Read( VmtNode node )
			{
				foreach ( var parent in (node.Values.GetValueOrDefault( "prefab" ) ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries ) )
					if ( visited.Add( parent ) && prefabs.GetBlock( parent ) is { } inherited ) Read( inherited );
				foreach ( var (key, value) in node.Values ) fields[key] = value;
				foreach ( var block in node.Children )
					if ( block.Name is "attributes" or "visuals" )
						foreach ( var (key, value) in block.Values ) fields[key] = value;
			}
		}
	}

	private protected override IEnumerable<EntityDefinition> WeaponDefinitions( IEnumerable<SourceModelWeaponData> scripts )
	{
		yield return Css.Prefabs.Effects.Explosion( Ident, "c4_explosion", "C4.Explode", 1750 );
		yield return Css.Prefabs.Effects.Explosion( Ident, "explosion", "HEGrenade.Explode", 350 );
		foreach ( var data in scripts.OfType<ItemWeapon>() )
		{
			var name = data.ClassName["weapon_".Length..];
			if ( Csgo.Prefabs.Equipment.IsSupported( data.ClassName ) )
			{
				foreach ( var part in Csgo.Prefabs.Equipment.Build( data, data.ThrowSpeed ) ) yield return part;
				continue;
			}
			var hold = data.WeaponType?.ToLowerInvariant() switch
			{
				"pistol" => "pistol",
				"shotgun" => "shotgun",
				"rifle" or "sniperrifle" or "submachinegun" or "machinegun" => "rifle",
				_ => null
			};
			if ( hold is null ) continue;
			var title = name.Replace( '_', ' ' ).ToUpperInvariant();
			var bucket = hold == "pistol" ? WeaponBucket.Sidearm : hold == "shotgun" ? WeaponBucket.ShotgunOrPrecision : WeaponBucket.Primary;
			var parts = data.IsRevolver
				? EntityPrefab.WeaponSet<Csgo.Revolver>( Ident, bucket, name, title, data.WorldModel, data.ViewModel, w =>
				{
					Configure( w );
					w.SecondaryDelay = data.AlternateCycle;
				}, view => view.SecondaryWindup = "prepare" )
				: EntityPrefab.WeaponSet<Csgo.Firearm>( Ident, bucket, name, title, data.WorldModel, data.ViewModel, Configure );
			foreach ( var part in parts ) yield return part;

			void Configure( Csgo.Firearm weapon )
			{
				weapon.DisplayName = $"CS:GO {title}";
				weapon.HoldType = name == "elite" ? WeaponHolds.DualPistols : hold;
				if ( data.AlternateSpread is { } alternate ) weapon.AlternateSpread = BulletWeapon.SpreadDegrees( alternate );
				weapon.Ballistics = weapon.Ballistics with
				{
					SpreadBase = BulletWeapon.SpreadDegrees( data.StandingSpread ),
					SpreadGrowth = BulletWeapon.SpreadDegrees( data.FiringSpread ),
					SpreadRecovery = data.RecoveryTime
				};
				weapon.PrimaryAutomatic = data.FullAuto == true;
				weapon.MuzzleFlashParticle = data.FirstPersonFlash;
				weapon.Silenced = data.SilencerMode != 0;
				if ( data.SilencerMode == 1 )
				{
					weapon.Secondary = Weapon.SecondaryFires.Silencer;
					weapon.SilencerBodyGroup = "silencer";
				}
				if ( data.Zoom.Count > 0 )
				{
					weapon.Secondary = Weapon.SecondaryFires.Zoom;
					weapon.ZoomLevels = data.Zoom;
				}
				if ( data.Burst is { Interval: > 0, Cycle: > 0 } )
				{
					weapon.Secondary = Weapon.SecondaryFires.Burst;
					weapon.Burst = data.Burst;
				}
			}
		}
	}
}
