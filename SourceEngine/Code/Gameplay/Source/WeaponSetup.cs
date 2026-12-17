using System.Runtime.CompilerServices;
using System;

namespace Source1;

/// <summary>Configures a mounted weapon from its weapon script and viewmodel: ammo, damage, HUD icon, sounds, flash, brass and clip timing.</summary>
sealed class WeaponSetup
{
	Task<bool> _configured;
	public SourceModelWeaponData Data;
	public Model ViewModel { get; private set; }
	public string FlashType;
	public float FlashScale = 1;
	public float NpcDamageScale = 1;
	public ShellEjection Brass;
	public string WeaponType;
	public ViewModelMotion.Settings Motion { get; private set; } = ViewModelMotion.Settings.Default;
	public float? PumpDelay;
	public float EmptyTubeReadyTime { get; private set; }
	public (float Partial, float Empty)? MagazineReloadTimes;
	/// <summary>When the magazine fills and how long the clip lasts, for a reload that partially loaded and for an empty one. See <see cref="SourceGameMount.IsReloadFillEvent"/>.</summary>
	public ((float Fill, float Length) Partial, (float Fill, float Length) Empty)? ReloadFill;
	float? PlayerDamage;
	SoundEvent FireSound;

	// Native weapons can also use mounted viewmodels. Only those need externally owned setup state.
	static readonly ConditionalWeakTable<BaseCombatWeapon, WeaponSetup> NativeWeapons = new();
	static readonly HashSet<string> Warmed = new();

	static string WorldModelPath( BaseCombatWeapon weapon ) => weapon.WorldModelPrefab?.GetComponentInChildren<MountedModel>()?.ModelPath;

	public static WeaponSetup Of( BaseCombatWeapon weapon )
	{
		if ( !weapon.IsValid() ) return null;
		if ( weapon is Weapon mounted ) return mounted.Setup;
		return NativeWeapons.TryGetValue( weapon, out var setup ) ? setup : null;
	}

	/// <summary>
	/// NPC-only tuning while an NPC holds the weapon: the script's single_shot_npc sound and NPC damage, scaled down
	/// for Counter-Strike. A player who picks the weapon up gets the player's. False until the weapon is configured.
	/// </summary>
	public bool ApplyHolder( BulletWeapon weapon, bool npc )
	{
		if ( PlayerDamage is not { } playerDamage ) return false;
		var data = Data;
		var damage = npc ? (data?.NpcDamage ?? playerDamage) * NpcDamageScale : playerDamage;
		weapon.Ballistics = weapon.Ballistics with { Damage = damage };
		var npcSound = npc ? Sounds.WeaponSound( data, "single_shot_npc" ) : null;
		if ( (npcSound ?? Sounds.WeaponSound( data, Sounds.FireSoundRole( weapon ) ) ?? FireSound) is { } sound ) weapon.AttackSound = sound;
		return true;
	}

	/// <summary>Run before inventory pickup seeds reserves or donates duplicate weapon ammo.</summary>
	public void ConfigureAmmo( Weapon weapon )
	{
		Data ??= ReadData( weapon );
		ApplyAmmo( weapon, Data );

		if ( weapon is { SecondaryPickupAmmo: < 0, UsesSecondaryClip: false } && Data is { SecondaryClipSize: -1, SecondaryDefaultClip: > 0 } )
			weapon.SecondaryPickupAmmo = Data.SecondaryDefaultClip.Value;
		if ( weapon is { UsesSecondaryClip: true, Clip2: < 0 } && Data is { SecondaryClipSize: > 0, SecondaryDefaultClip: >= 0 } )
			weapon.Clip2 = Data.SecondaryDefaultClip.Value;

		// A fresh pickup carries default_clip rounds in total. Preserve the rounds left in dropped weapons.
		if ( Data is { ClipSize: > 0, DefaultClip: >= 0 } data && weapon.UsesPrimaryClip )
		{
			weapon.StartingAmmo = 0;
			if ( weapon.Clip1 < 0 ) weapon.Clip1 = data.DefaultClip.Value;
		}
	}

	internal static string PrimaryAmmo( BaseCombatWeapon weapon )
	{
		var setup = Of( weapon );
		if ( setup is null ) return weapon?.PrimaryAmmoType?.Title;
		setup.Data ??= ReadData( weapon );
		return setup.Data?.PrimaryAmmo ?? weapon.PrimaryAmmoType?.Title;
	}

	internal static SourceModelWeaponData ReadData( BaseCombatWeapon weapon )
	{
		var definition = weapon.ViewModelPrefab?.GetComponentInChildren<MountedModel>();
		if ( !definition.IsValid() ) return null;
		return definition.SourceMount?.FindWeaponScript( definition.ModelPath, WorldModelPath( weapon ), definition.FallbackModelPath,
			weapon.ViewModelPrefab.GetComponentInChildren<ViewModel>()?.WeaponClass );
	}

	internal static void ApplyInventoryData( BaseCombatWeapon weapon, SourceModelWeaponData data )
	{
		if ( data is null ) return;
		if ( !Application.IsDedicatedServer && weapon.DisplayIcon is null && data.Icon is { } icon )
			weapon.DisplayIcon = Texture.Load( icon );
		if ( data.BucketPosition is { } position ) weapon.SlotOrder = position;
		if ( data.Weight is { } weight ) weapon.Value = weight;
		if ( data.PrimaryAmmoResource is { } primary ) weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( primary );
		if ( data.SecondaryAmmoResource is { } secondary ) weapon.SecondaryAmmoType = GameResource.Load<BaseAmmoResource>( secondary );
		if ( data.SecondaryClipSize > 0 && weapon.UsesSecondaryClip ) weapon.SecondaryClipSize = data.SecondaryClipSize;
		if ( data.ClipSize > 0 && weapon.UsesAmmo ) weapon.ClipMaxSize = data.ClipSize;
		if ( data is { ClipSize: -1, DefaultClip: >= 0 } && weapon.UsesAmmo && weapon.PrimaryAmmoType is not null )
		{
			weapon.UsesClips = false;
			weapon.StartingAmmo = data.DefaultClip.Value;
		}
	}

	static void ApplyAmmo( BaseCombatWeapon weapon, SourceModelWeaponData data )
	{
		if ( data is null ) return;
		ApplyInventoryData( weapon, data );
		// Counter-Strike scripts carry fire rate and ballistics; HL2 keeps them in code, so its catalog supplies them.
		if ( data.CycleTime is { } cycle ) weapon.PrimaryDelay = weapon is Weapon mounted ? mounted.ScriptCycleTime( cycle ) : cycle;
		if ( data.FullAuto is { } automatic ) weapon.PrimaryAutomatic = automatic;
		if ( weapon is BulletWeapon bullet )
		{
			var ballistics = bullet.Ballistics;
			if ( data.Bullets is { } bullets ) ballistics = ballistics with { Pellets = bullets };
			if ( data.Range is { } range ) ballistics = ballistics with { Range = range };
			if ( data.PlayerDamage is { } damage ) ballistics = ballistics with { Damage = damage };
			bullet.Ballistics = ballistics;
			bullet.AlternateDamage = data.SecondaryPlayerDamage;
			bullet.AlternateRadius = data.SecondaryBlastRadius;
			bullet.AlternateProjectile = Projectile.ForAmmo( data.SecondaryAmmo );
		}
		if ( weapon is MeleeWeapon melee && data.PlayerDamage is { } meleeDamage ) melee.Damage = meleeDamage;
		if ( weapon is ProjectileWeapon projectile )
		{
			// Multiplayer rockets and frags take damage from the weapon script. The prefab supplies its stock value.
			var playerDamage = projectile.Kind is Projectile.Kinds.Rocket or Projectile.Kinds.Grenade ? data.ScriptDamage : data.PlayerDamage;
			if ( playerDamage is { } damage ) projectile.ProjectileDamage = damage;
			if ( projectile.Kind != Projectile.Kinds.Grenade && data.BlastRadius is { } radius ) projectile.ExplosionRadius = radius;
			projectile.NpcDamage = data.NpcDamage;
		}
	}

	/// <summary>Reads the mounted weapon script and animation timing once per weapon instance. A failed attempt is retried by the next call.</summary>
	public static Task ConfigureWeapon( BaseCombatWeapon weapon )
	{
		var state = weapon is Weapon mounted ? mounted.Setup : NativeWeapons.GetOrCreateValue( weapon );
		return state.ConfigureOnce( weapon );
	}

	Task ConfigureOnce( BaseCombatWeapon weapon )
	{
		if ( _configured is null || _configured.IsFaulted || _configured.IsCompletedSuccessfully && !_configured.Result )
			_configured = Configure( weapon );
		return _configured;
	}

	async Task<bool> Configure( BaseCombatWeapon weapon )
	{
		var definition = weapon.ViewModelPrefab?.GetComponentInChildren<MountedModel>();
		var names = weapon.ViewModelPrefab?.GetComponentInChildren<ViewModel>();
		if ( !definition.IsValid() || !names.IsValid() ) return true;
		var mount = await Sandbox.Mounting.Directory.Mount( definition.MountName );
		if ( !weapon.IsValid() || mount?.IsMounted != true ) return false;
		var model = await ModelLoader.LoadAsync( definition.ResourcePath );
		if ( !weapon.IsValid() || !model.IsValid() || model.IsError ) return false;
		if ( weapon is Weapon current && current.Setup != this ) return false;
		var worldModel = WorldModelPath( weapon );
		Data ??= ReadData( weapon );
		if ( Data is { } data )
		{
			ApplyAmmo( weapon, data );
			if ( Sounds.WeaponSound( data, Sounds.FireSoundRole( weapon ) ) is { } fire ) weapon.AttackSound = fire;
			if ( Sounds.WeaponSound( data, "empty" ) is { } empty ) weapon.DryFireSound = empty;
			if ( weapon is MeleeWeapon melee )
			{
				if ( Sounds.WeaponSound( data, "melee_hit" ) is { } hit ) melee.HitSound = hit;
				if ( Sounds.WeaponSound( data, "melee_hit_world" ) is { } worldHit ) melee.HitWorldSound = worldHit;
			}
		}
		// Without its script (Garry's Mod's copy of Counter-Strike) the shot is the sound script the
		// viewmodel's own events are named after: Weapon_AK47.Clipout's weapon fires Weapon_AK47.Single.
		if ( Data is null && weapon is BulletWeapon && ShotSoundOf( model, definition.MountName ) is { } shot ) weapon.AttackSound = shot;
		WeaponType = Data?.WeaponType;
		FlashType = WeaponEffects.FlashType( model );
		if ( mount is SourceGameMount source )
		{
			Motion = source.ViewModelMovement;
			source.ApplyWeaponDefaults( weapon, this, worldModel );
		}
		Brass = Data?.ShotBrass ?? BrassOf( model, mount as SourceGameMount );
		if ( weapon is BulletWeapon gun )
		{
			if ( Data?.Bullets is null && gun.PelletCountSetting is { Length: > 0 } setting
				&& mount.GetByPath( $"mount://{mount.Ident}/cfg/skill.cfg.json" ) is SkillConfigLoader skill
				&& skill.Values.TryGetValue( setting, out var pellets ) )
				gun.Ballistics = gun.Ballistics with { Pellets = (int)pellets };
			PlayerDamage = gun.Ballistics.Damage;
			FireSound = weapon.AttackSound;
		}
		ViewModel = model;
		var clips = WeaponClips.Resolve( model, names, weapon is Weapon { UsesDeployedClips: true } deployed ? deployed.DeployedActivitySuffix : null );
		float Duration( string clip ) => WeaponClips.Duration( model, clip );
		EmptyTubeReadyTime = Duration( clips.EmptyTubeReady );
		var draw = Duration( clips.Draw );
		// A shorter draw layer can release the weapon early. A longer layer can play past readiness.
		if ( names.ActionVariants( ModelSequences.Of( model ), model.AnimationClips(), clips.Draw ) is [var layerDraw]
			&& Duration( layerDraw.Name ) is > 0 and var layerDuration )
			draw = draw > 0 ? Math.Min( draw, layerDuration ) : layerDuration;
		if ( mount is SourceGameMount { UseDrawSequenceDuration: true } && weapon.DeployTime > 0 && draw > 0 && names.DrawPlaybackRate > 0 )
			weapon.DeployTime = draw / names.DrawPlaybackRate;
		if ( weapon is ProjectileWeapon projectile && clips.Throws )
		{
			if ( projectile.Kind == Projectile.Kinds.Bugbait && clips.SecondaryFire is not null )
				projectile.SecondaryDelay = Duration( clips.SecondaryFire );
			projectile.ThrowClips = projectile.ConfigureThrow( model, clips );
			// Thrown weapons draw a new item rather than swapping a magazine.
			weapon.ReloadTime = draw;
			projectile.RedrawDuration = weapon.ReloadTime;
			weapon.AttackSound = null;
		}
		var reloadRate = names.ReloadPlaybackRate > 0 ? names.ReloadPlaybackRate : 1;
		float ReloadDuration( string clip ) => Duration( clip ) / reloadRate;
		if ( mount is SourceGameMount fillMount && !clips.Incremental && weapon.UsesAmmo && weapon is BulletWeapon or ProjectileWeapon )
		{
			(float, float)? Timing( string clip )
			{
				var length = clip is null ? 0 : ReloadDuration( clip );
				if ( length <= 0 ) return null;
				return ModelSequences.Of( model ).Get( clip )?.Events.FirstOrDefault( fillMount.IsReloadFillEvent ) is { } e ? (Math.Clamp( e.Cycle, 0.05f, 1 ) * length, length) : null;
			}
			var partial = Timing( clips.ChamberedReload ?? clips.Reload );
			var emptied = Timing( clips.LongReload ?? clips.EmptyReload ?? clips.Reload );
			if ( partial is { } p ) ReloadFill = (p, emptied ?? p);
		}
		var reload = clips.Incremental ? Data?.ShellInsertTime ?? ReloadDuration( clips.ReloadInsert ) : ReloadDuration( clips.Reload );
		if ( clips.ReloadInsertLayer is { } layer && ReloadDuration( layer ) is > 0 and var loopDuration ) reload = loopDuration;
		if ( reload > 0 && weapon.UsesAmmo )
		{
			weapon.ReloadTime = reload;
			if ( clips.EmptyReload is not null && ReloadDuration( clips.EmptyReload ) is > 0 and var empty )
				MagazineReloadTimes = (reload, empty);
		}
		if ( weapon is ProjectileWeapon { Kind: Projectile.Kinds.Bolt } crossbow
			&& ModelSequences.Of( model ).Get( clips.Reload )?.Events.FirstOrDefault( e => e.Id == AnimEvents.WeaponThrow ) is { } charge )
			crossbow.BoltChargeDelay = charge.Cycle * reload;
		if ( clips.Incremental && weapon.UsesAmmo )
		{
			weapon.IncrementalReloading = true;
			weapon.CanCancelReload = true;
			var manualPump = weapon is BulletWeapon { AutomaticPump: false };
			var start = ReloadDuration( clips.Reload );
			// A manual pump opens the loading gate and then plays the first insert before the shell enters.
			if ( start > 0 ) weapon.ReloadStartTime = start + (manualPump ? reload : 0);
			weapon.FirstShellReloadTime = 0;
			var pump = Duration( clips.Pump );
			if ( pump > 0 && !manualPump )
			{
				PumpDelay = Duration( clips.Fire );
				weapon.PrimaryDelay = Math.Max( weapon.PrimaryDelay, PumpDelay.Value + pump );
			}
		}
		if ( weapon is BulletWeapon bullet )
		{
			bullet.DryFireDuration = Duration( clips.DryFire );
			if ( Data?.ClassName == "weapon_357"
				&& ModelSequences.Of( model ).Get( clips.Reload )?.Events.FirstOrDefault( e => e.Id == AnimEvents.WeaponReload ) is { } eject )
				bullet.CylinderEjection = (eject.Cycle * reload, definition.MountName);
			var secondary = Duration( clips.SecondaryFire );
			if ( clips.ReloadEnd is not null ) bullet.ReloadFinishDuration = ReloadDuration( clips.ReloadEnd );
			if ( bullet.Secondary == Weapon.SecondaryFires.DoubleShot && secondary > 0 )
			{
				bullet.AlternatePumpDelay = secondary;
				bullet.PumpDuration = Duration( clips.Pump );
			}
		}
		// Warm each weapon's mounted dependencies once, keyed by path only so no
		// model or task is rooted past scene teardown.
		if ( Warmed.Add( model.ResourcePath + "|" + worldModel ) ) await WarmResources( weapon, model, Data );
		return true;
	}

	static async Task WarmResources( BaseCombatWeapon weapon, Model model, SourceModelWeaponData data )
	{
		var mount = MountContent.Of( model );
		var sounds = (data?.Sounds.Values ?? Enumerable.Empty<string>())
			.Where( path => Sandbox.Mounting.Directory.Get( MountContent.Of( path ) )?.GetByPath( path ) is not null )
			.Select( path => GameResource.Load<SoundEvent>( path ) )
			.Concat( ModelSequences.Of( model ).Events.Where( Sounds.IsSoundEvent ).Select( e => Sounds.Sound( e.Options, mount ) ) )
			.Where( s => s is not null ).SelectMany( s => s.Sounds ).Distinct().ToArray();
		if ( !Application.IsDedicatedServer )
			foreach ( var sound in sounds ) await sound.LoadAsync();
		if ( !Application.IsDedicatedServer && weapon is ProjectileWeapon { Kind: Projectile.Kinds.Rocket } )
			await ModelLoader.LoadAsync( $"mount://{mount}/{Hl2.Rocket.LaunchModel}.vmdl" );
		if ( !Application.IsDedicatedServer && data?.MagazineModel is { } magazine
			&& Sandbox.Mounting.Directory.Get( mount )?.GetByPath( $"mount://{mount}/{magazine}.vmdl" ) is not null )
			await ModelLoader.LoadAsync( $"mount://{mount}/{magazine}.vmdl" );
		var projectile = (weapon as ProjectileWeapon)?.ProjectileModel ?? Projectile.ModelFor( (weapon as BulletWeapon)?.AlternateProjectile );
		if ( !string.IsNullOrWhiteSpace( projectile ) ) await ModelLoader.LoadAsync( $"mount://{mount}/{projectile}.vmdl" );
	}

	static SoundEvent ShotSoundOf( Model model, string mountName ) => ModelSequences.Of( model ).Events
		.Where( Sounds.IsSoundEvent ).Select( e => e.Options?.Split( '.' ) is [var prefix, _] ? prefix : null ).Where( x => x is not null )
		.GroupBy( x => x, StringComparer.OrdinalIgnoreCase ).OrderByDescending( g => g.Count() )
		.Select( g => Sounds.Sound( g.Key + ".Single", mountName ) ).FirstOrDefault( x => x is not null );

	/// <summary>CL_EVENT_EJECTBRASS1 leaves from the second attachment; Counter-Strike's brass events name theirs.</summary>
	static ShellEjection BrassOf( Model model, SourceGameMount mount )
	{
		foreach ( var e in ModelSequences.Of( model ).Events )
		{
			if ( e.Id == AnimEvents.EjectBrass1 && model.Attachments.All.Count > 1 )
				return new( WeaponEffects.ShellModel( int.TryParse( e.Options, out var type ) ? type : 0 ), model.Attachments.All[1].Name );
			if ( mount?.ReadBrassEvent( e ) is { } brass ) return brass;
		}
		return null;
	}
}
