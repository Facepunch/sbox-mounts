using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FirearmPrefab( string id, FirearmData data, string hold, int slot, float? delay, int pellets ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string mount = $"mount://{Host.Ident}";
		string path = $"{mount}/{data.PickupModel}";
		var model = Model.Load( path );
		var view = GameObject.GetPrefab( $"{mount}/entities/parts/{id}_view.prefab" );
		var world = GameObject.GetPrefab( $"{mount}/entities/parts/{id}_world.prefab" );
		var ammo = GameResource.Load<BaseAmmoResource>( $"{mount}/{data.Ammo}" );
		var draw = Clip.Load( $"{mount}/{data.ViewModel}/Load.anim" );
		if ( model is not { IsError: false } || !view.IsValid() || !world.IsValid() || ammo is null || draw is null || data.DrawSpeed <= 0 ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", data.Title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, data.Title ) { NetworkMode = NetworkMode.Object };
			var renderer = root.AddComponent<ModelRenderer>();
			renderer.Model = model;
			Base.ModelSkins.Apply( renderer, Host.Ident, data.PickupSkins );
			var hull = root.AddComponent<BoxCollider>();
			hull.Center = model.Bounds.Center;
			hull.Scale = model.Bounds.Size;
			root.AddComponent<Rigidbody>();
			Firearm weapon;
			if ( data.BeanBag is { } bag ) weapon = bag.Create( root, mount, data );
			else if ( data.AlternatePellets > 0 )
			{
				var alt = root.AddComponent<BetaShotgun>();
				var clip = Clip.Load( $"{mount}/{data.ViewModel}/Shoot2.anim" );
				alt.DischargeTime = Weapon.FireTweenDuration + Base.AnimationNotify.TimeOf( clip, "Notify_AltFire" ) / data.AlternateSpeed;
				alt.SecondaryDelay = Weapon.FireTweenDuration + clip.Duration / data.AlternateSpeed;
				alt.AlternatePellets = data.AlternatePellets;
				alt.CanCancelReload = false;
				alt.ShellsPerBurst = data.AlternateAmmo;
				alt.AlternateSound = GameResource.Load<SoundEvent>( $"{mount}/sounds/weapons/{id}_alternate.sound" );
				weapon = alt;
			}
			else if ( data.ShotAmmoUse > 1 )
			{
				var shotgun = root.AddComponent<SawnOff>();
				shotgun.AttackDamageTags.Add( "double_shell" );
				shotgun.StandardPelletDamage = data.StandardPelletDamage;
				shotgun.ShellsPerShot = data.ShotAmmoUse;
				shotgun.SilencedSpread = Firearm.SpreadAngle( 0.8f, data.TraceDistance );
				shotgun.ReloadTime = Clip.Load( $"{mount}/{data.ViewModel}/Reload.anim" ).Duration / data.ReloadSpeed;
				if ( data.DualWield && Host.HasSequence( $"{mount}/{data.ViewModel}", "DualReload" ) )
					shotgun.DualReloadTime = Weapon.FireTweenDuration + Clip.Load( $"{mount}/{data.ViewModel}/DualReload.anim" ).Duration / data.ReloadSpeed;
				weapon = shotgun;
			}
			else if ( data.ScopeCorner is not null )
			{
				var rifle = root.AddComponent<Rifle>();
				rifle.Corner = Texture.Load( $"{mount}/{data.ScopeCorner}" );
				rifle.Reticle = Texture.Load( $"{mount}/{data.ScopeCenter}" );
				rifle.ZoomSound = SoundFile.Load( $"{mount}/{data.ZoomSound}" );
				rifle.EnterTime = Clip.Load( $"{mount}/{data.ViewModel}/StartZoom.anim" ).Duration / data.ZoomSpeed;
				rifle.ExitTime = Clip.Load( $"{mount}/{data.ViewModel}/EndZoom.anim" ).Duration / data.ZoomSpeed;
				rifle.ProjectileSpeed = data.ProjectileSpeed * Units.InchesPerUnit;
				rifle.ProjectileLife = data.ProjectileLife;
				rifle.AimDeviation = new Vector3( data.Accuracy, data.ScopedAccuracy, data.BotAccuracy ) * (1000 / data.TraceDistance);
				weapon = rifle;
			}
			else if ( data.MaximumExecutionLevel > 0 )
			{
				var revolver = root.AddComponent<Revolver>();
				revolver.ExecutionSound = GameResource.Load<SoundEvent>( $"{mount}/sounds/weapons/{id}_alternate.sound" );
				revolver.ExecutionCost = data.ExecutionCost;
				revolver.ExecutionAimTime = data.ExecutionAimTime;
				revolver.ExecutionDamageMultiplier = data.ExecutionDamageMultiplier;
				revolver.ExecutionReticle = Texture.Load( $"{mount}/{data.ExecutionReticle}" );
				revolver.ExecutionBarColor = data.ExecutionBarColor;
				revolver.MaximumExecutionLevel = data.MaximumExecutionLevel;
				revolver.ExecutionKillGain = data.ExecutionKillGain;
				weapon = revolver;
			}
			else if ( data.DualWield )
			{
				var dual = root.AddComponent<DualFirearm>();
				if ( data.UsesDualFireClip && Host.HasSequence( $"{mount}/{data.ViewModel}", "DualFire" ) )
					dual.DualFireTime = Clip.Load( $"{mount}/{data.ViewModel}/DualFire.anim" ).Duration / data.ShootSpeed;
				weapon = dual;
			}
			else weapon = root.AddComponent<Firearm>();
			weapon.ShotgunDamage = data.ShotgunDamage;
			weapon.PistolHeadMultiplier = data.PistolHeadMultiplier;
			weapon.CanDrop = data.CanDrop;
			weapon.FetchAnimalClass = data.FetchAnimalClass;
			weapon.CanDropMultiplayer = data.CanDropMultiplayer;
			weapon.PickupRenderer = renderer;
			data.EquipSounds.Apply( weapon, Host.Ident );
			weapon.FireOffset = data.FireOffset.WithY( -data.FireOffset.y ) * Units.InchesPerUnit;
			weapon.ViewOffset = data.ViewOffset;
			weapon.GunshotRange = Host.GunshotRange;
			weapon.Motion = data.Motion;
			data.Crosshair.Apply( weapon, Host.Ident );
			weapon.Threat = data.Threat;
			weapon.CanBlockMelee = data.CanBlockMelee;
			weapon.BumpStartsFight = data.BumpStartsFight;
			weapon.DisplayName = data.Title;
			weapon.ShootSpeedVariation = data.ShootSpeedVariation / data.ShootSpeed;
			weapon.ViewModelPrefab = view;
			data.Silencer?.Apply( weapon, Host.Ident );
			weapon.WorldModelPrefab = world;
			weapon.PrimaryAmmoType = ammo;
			weapon.UsesClips = data.ClipSize > 0;
			if ( weapon.UsesClips )
			{
				weapon.ClipMaxSize = data.ClipSize;
				weapon.ReloadTime = data.ReloadTween + Clip.Load( $"{mount}/{data.ViewModel}/Reload.anim" ).Duration / data.ReloadSpeed;
			}
			weapon.DeadNpcAmmo = data.DeadNpcAmmo;
			weapon.StartingAmmo = data.PickupAmmo;
			weapon.MagazineOnlyPickup = data.MagazineOnlyPickup;
			weapon.MultiplayerPickupAmmo = data.MultiplayerPickupAmmo;
			float clipTime = Clip.Load( $"{mount}/{data.ViewModel}/Shoot1.anim" ).Duration / data.ShootSpeed;
			if ( delay.HasValue ) weapon.HeldFireClipTime = clipTime;
			// The machine gun can refire on animation completion or its fire-rate timer, whichever comes first.
			weapon.PrimaryDelay = delay ?? (data.FireRate > 0 ? System.Math.Min( 1 / data.FireRate, Firearm.FireTweenDuration + clipTime ) : clipTime);
			if ( delay is null && (data.FireRate <= 0 || Firearm.FireTweenDuration + clipTime <= 1 / data.FireRate) ) weapon.FireAnimationTime = clipTime;
			weapon.AttackSound = GameResource.Load<SoundEvent>( $"{mount}/sounds/weapons/{id}_fire.sound" );
			weapon.DeployTime = draw.Duration / data.DrawSpeed;
			// The trace offsets each axis by half the accuracy value times 1,000 at full range.
			float cone = Firearm.SpreadAngle( data.Accuracy, data.TraceDistance );
			if ( data.SinglePlayerAccuracy is { } singlePlayer ) weapon.SinglePlayerSpread = Firearm.SpreadAngle( singlePlayer, data.TraceDistance );
			weapon.Ballistics = new() { Pellets = pellets, Damage = data.Damage, Force = data.Momentum * Units.InchesPerUnit, Range = data.TraceDistance * Units.InchesPerUnit, Radius = 0, SpreadBase = Vector2.One * cone, SpreadGrowth = Vector2.Zero };
			weapon.HoldType = hold;
			weapon.PreferredSlot = slot;
			if ( !string.IsNullOrEmpty( data.Icon ) ) weapon.DisplayIcon = Texture.Load( $"{mount}/textures/{data.Icon}.vtex" );
		}
		return builder.Create();
	}

}
