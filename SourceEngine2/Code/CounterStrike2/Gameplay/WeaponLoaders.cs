using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using SourceEngine2.Base;
using SourceEngine2.Formats;
using System;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.CounterStrike2;

sealed record WeaponDefinition( string Name, string Title, string Model, string Sound, string HoldType, string Ammo,
	float Damage, float CycleTime, float Range, float Spread, float ReloadTime, int Pellets, int ClipSize, int Reserve, bool Automatic )
{
	public Dictionary<string, string> ViewClips { get; init; }
	public Vector3? HeldOffset { get; init; }
	public string Flash { get; init; }
	public float[] ZoomLevels { get; init; }
	public string DrySound { get; init; }
	public string ZoomSound { get; init; }
	public bool HasScope { get; init; }
	public string Projectile { get; init; }
	public string Wick { get; init; }
	public bool Heals { get; init; }
	public string NpcIdle { get; init; }
	public string NpcShoot { get; init; }
	public string NpcReload { get; init; }
	public string Casing { get; init; }
}

sealed class AmmoLoader( string title, int reserve ) : ResourceLoader
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = reserve };
}

sealed class WeaponClipLoader( Content content, string file ) : ResourceLoader
{
	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes )
			return null;

		foreach ( var item in CompiledResource.Read( bytes ).ReadData().Items( "m_secondaryAnimations" ) )
		{
			if ( item is not KV data || data.Text( "m_skeleton" ) is not { } rig || !rig.Contains( "/weapons/" ) )
				continue;

			var path = System.IO.Path.ChangeExtension( rig, ".skel" );
			return content.FindDependency( path, ResourceType.AnimationSkeleton ) is { } uri
				? CompiledAnimation.CreateClip( Path, data, Skeleton.Load( uri ) ) : null;
		}

		return null;
	}
}

sealed class WeaponLoader( GameMount mount, WeaponDefinition weapon ) : ResourceLoader
{
	private const string Arms = "weapons/models/shared/arms/weapon_arms.vmdl";

	private PrefabFile prefab;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.PrefabFile;
		return name is "view.prefab" or "held.prefab" ? new Presentation( mount, weapon, name == "view.prefab" ) : null;
	}

	protected override object Load()
	{
		var modelPath = mount.Uri( weapon.Model );
		if ( Sandbox.Model.Load( modelPath ) is not { IsError: false } model )
			return null;

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", weapon.Title )
			.WithMetadata( "Group", mount.Title ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, weapon.Title ) { NetworkMode = NetworkMode.Object };
			var dropped = new GameObject( go, true, "Dropped model" );
			dropped.AddComponent<ModelRenderer>().Model = model;
			go.AddComponent<Source2Dropped>().Model = dropped;
			var solid = go.AddComponent<BoxCollider>();
			solid.Center = model.Bounds.Center;
			solid.Scale = model.Bounds.Size;
			go.AddComponent<Rigidbody>();

			if ( weapon.Name == "molotov" )
				dropped.AddComponent<Source2Liquid>();

			BaseCombatWeapon gun;
			if ( weapon.Heals )
			{
				gun = go.AddComponent<Source2Healthshot>();
				gun.DisplayName = weapon.Title;
				gun.HoldType = weapon.HoldType;
				gun.PreferredSlot = 4;
			}
			else if ( weapon.Projectile is not null )
			{
				var grenade = go.AddComponent<Source2Grenade>();
				grenade.Projectile = GameObject.GetPrefab( mount.Uri( weapon.Projectile ) );
				grenade.Plant = weapon.HoldType == "bomb";
				gun = grenade;
				gun.DisplayName = weapon.Title;
				gun.HoldType = weapon.HoldType;
				gun.PreferredSlot = weapon.HoldType == "bomb" ? 4 : 3;
			}
			else if ( weapon.HoldType == "melee" )
			{
				gun = go.AddComponent<Source2Knife>();
				gun.DisplayName = weapon.Title;
				gun.HoldType = weapon.HoldType;
				gun.PreferredSlot = 0;
			}
			else
			{
				var firearm = go.AddComponent<Source2Weapon>();
				Configure( firearm );
				gun = firearm;
			}

			var icon = $"panorama/images/icons/equipment/{weapon.Name}.vsvg";
			if ( mount.Has( $"{icon}_c" ) )
				gun.DisplayIcon = Texture.Load( mount.Uri( $"{icon}.vtex" ) );
			gun.ViewModelPrefab = GameObject.GetPrefab( $"{Path}/view.prefab" );
			gun.WorldModelPrefab = GameObject.GetPrefab( $"{Path}/held.prefab" );
		}
		return prefab = builder.Create();
	}

	private void Configure( Source2Weapon gun )
	{
		gun.DisplayName = weapon.Title;
		gun.NpcIdle = weapon.NpcIdle;
		gun.NpcShoot = weapon.NpcShoot;
		gun.NpcReload = weapon.NpcReload;
		gun.PreferredSlot = weapon.HoldType == "pistol" ? 1 : 2;
		gun.HoldType = weapon.HoldType;
		if ( weapon.ViewClips?.ContainsKey( "fire_left" ) == true )
			gun.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
		gun.UsesAmmo = gun.UsesClips = true;
		gun.PrimaryAmmoType = weapon.Ammo is null ? null : GameResource.Load<BaseAmmoResource>( mount.Uri( $"ammo/{weapon.Ammo}.ammo" ) );
		gun.ClipMaxSize = weapon.ClipSize;
		gun.ZoomLevels = [.. weapon.ZoomLevels ?? []];
		gun.HasScope = weapon.HasScope;
		if ( weapon.ZoomSound is not null )
			gun.ZoomSound = GameResource.Load<SoundEvent>( weapon.ZoomSound );
		if ( weapon.HasScope )
		{
			gun.ScopeMask = Texture.Load( mount.Uri( "panorama/images/hud/scope/scope_circle_png.vtex" ) );
			gun.ScopeLens = Texture.Load( mount.Uri( "panorama/images/hud/scope/scope_lens_tga.vtex" ) );
		}
		gun.StartingAmmo = weapon.Reserve;
		gun.ReloadTime = weapon.ReloadTime;
		gun.IncrementalReloading = weapon.ReloadTime < 1;
		gun.PrimaryDelay = weapon.CycleTime;
		gun.PrimaryAutomatic = weapon.Automatic;
		gun.Ballistics = new()
		{
			Damage = weapon.Damage,
			Pellets = weapon.Pellets,
			Range = weapon.Range,
			SpreadBase = new Vector2( weapon.Spread, weapon.Spread )
		};
		if ( weapon.Sound is not null )
			gun.AttackSound = GameResource.Load<SoundEvent>( weapon.Sound );
		if ( weapon.DrySound is not null )
			gun.DryFireSound = GameResource.Load<SoundEvent>( weapon.DrySound );
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
	}

	private sealed class Presentation( GameMount mount, WeaponDefinition weapon, bool view ) : ResourceLoader
	{
		private PrefabFile prefab;

		protected override object Load()
		{
			if ( Sandbox.Model.Load( mount.Uri( weapon.Model ) ) is not { IsError: false } model )
				return null;

			var animated = view && weapon.ViewClips is not null;
			var builder = new PrefabBuilder().WithName( Path );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var go = new GameObject( true, view ? "View model" : "Held model" );
				var visual = new GameObject( go, true, "Model" );
				var renderer = visual.AddComponent<SkinnedModelRenderer>();
				renderer.Model = animated ? Sandbox.Model.Load( mount.Uri( Arms ) ) : model;
				renderer.UseAnimGraph = animated;
				var presentation = animated ? go.AddComponent<Source2ViewModel>() : go.AddComponent<BaseWeaponModel>();
				presentation.Renderer = renderer;

				var muzzle = new GameObject( visual, true, "Muzzle" );
				muzzle.LocalPosition = animated
					? new Vector3( 17 + model.Bounds.Maxs.x, -5, -2 )
					: new Vector3( model.Bounds.Maxs.x, model.Bounds.Center.y, model.Bounds.Center.z );
				presentation.MuzzleGameObject = muzzle;
				presentation.MuzzleEffect = null;
				if ( weapon.Flash is not null )
					presentation.MuzzleEffect = GameObject.GetPrefab( mount.Uri( weapon.Flash ) );

				presentation.EjectBrass = null;
				if ( weapon.Casing is not null )
				{
					var port = new GameObject( visual, true, "Ejection port" );
					port.LocalPosition = animated ? new Vector3( 17, -6, -3 ) : model.Bounds.Center;
					port.LocalRotation = Rotation.FromYaw( -90 );
					presentation.ShellEjectGameObject = port;
					presentation.EjectBrass = GameObject.GetPrefab( mount.Uri( weapon.Casing ) );
				}

				if ( weapon.Name == "molotov" )
					go.AddComponent<Source2Liquid>();

				var parts = new List<SkinnedModelRenderer> { renderer };
				if ( presentation is Source2ViewModel animator )
				{
					var gun = new GameObject( visual, true, "Gun" ).AddComponent<SkinnedModelRenderer>();
					gun.Model = model;
					gun.UseAnimGraph = false;
					animator.Gun = gun;
					parts.Add( gun );
					AddClips( animator );
					if ( weapon.Wick is not null )
					{
						gun.CreateBoneObjects = true;
						var wick = go.AddComponent<Source2Wick>( false );
						wick.Effect = GameObject.GetPrefab( mount.Uri( weapon.Wick ) );
					}
				}

				if ( !view && weapon.ViewClips?.ContainsKey( "idle" ) == true )
					go.AddComponent<Source2HeldModel>().Idle = Clip.Load( mount.Uri( $"entities/weapons/{weapon.Name}/idle.anim" ) );

				if ( !view && model.Bones.GetBone( "weapon" ) is { } grip )
					visual.LocalPosition = weapon.HeldOffset ?? -grip.LocalTransform.Position;

				if ( view )
				{
					visual.LocalPosition = animated ? Vector3.Zero : new Vector3( 20, -7, -8 ) - model.Bounds.Center;
					foreach ( var part in parts )
					{
						part.RenderOptions.Game = false;
						part.RenderOptions.Overlay = true;
						part.RenderType = ModelRenderer.ShadowRenderType.Off;
					}
				}
			}
			return prefab = builder.Create();
		}

		private void AddClips( Source2ViewModel animator )
		{
			foreach ( var (role, path) in weapon.ViewClips )
			{
				animator.Clips.Add( new()
				{
					Role = role,
					Arms = Clip.Load( mount.Uri( System.IO.Path.ChangeExtension( path, ".anim" ) ) ),
					Gun = Clip.Load( mount.Uri( $"entities/weapons/{weapon.Name}/{role}.anim" ) )
				} );

				foreach ( var (time, sound) in mount.ClipSounds( path ) )
					animator.Sounds.Add( new() { Role = role, Time = time, Sound = GameResource.Load<SoundEvent>( sound ) } );
			}
		}

		protected override void Shutdown()
		{
			PrefabBuilder.Destroy( prefab );
			prefab = null;
		}
	}
}

sealed class SoundEventLoader( GameMount mount, IReadOnlyDictionary<string, KV> events, string name ) : ResourceLoader
{
	protected override object Load()
	{
		var data = CompiledSoundEvent.Read( events, name );
		var sound = new SoundEvent
		{
			Sounds = data.Sounds.Select( x => SoundFile.Load( mount.Uri( x ) ) ).Where( x => x is not null ).ToList(),
			Volume = data.Volume,
			Pitch = data.Pitch,
			UI = data.Is2D
		};
		if ( data.Distance > 0 )
			sound.Distance = data.Distance;
		return sound;
	}
}
