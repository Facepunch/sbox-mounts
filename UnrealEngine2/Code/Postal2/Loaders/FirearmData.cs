using System;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FirearmData
{
	public Weapon.SightThreat Threat;
	public bool BumpStartsFight, CanBlockMelee;
	public string ViewModel, PickupModel, FireSound, LeverSound, ActionSample, ActionNotify, Icon, Title;
	public EquipSounds EquipSounds;
	public string[] Skins, PickupSkins;
	public string Ammo;
	public string FetchAnimalClass;
	public bool CanDrop = true, CanDropMultiplayer = true;
	public bool DualWield, ShotgunDamage;
	public float StandardPelletDamage;
	public int PistolHeadMultiplier;
	public bool UsesDualFireClip;
	public bool KeepMuzzleFlash;
	public string CatModel, CatFlash;
	public string CatBone;
	public CatSilencer Silencer;
	public Transform CatPlacement;
	public bool AttachCat;
	public bool SupportsCat => CatModel is not null || AttachCat;
	public int PickupAmmo, ClipSize;
	public Vector2 DeadNpcAmmo;
	public bool MagazineOnlyPickup;
	public int? MultiplayerPickupAmmo;
	public float Damage, Momentum, Accuracy, DrawSpeed, ReloadSpeed = 1, FireRate;
	public float? SinglePlayerAccuracy;
	public float ShootSpeed = 1, ShootSpeedVariation, IdleSpeed = 0.5f;
	public Color ExecutionBarColor;
	public int MaximumExecutionLevel, ExecutionKillGain, ExecutionCost;
	public float ExecutionAimTime, ExecutionDamageMultiplier;
	public Weapon.ViewMotion Motion;
	public WeaponCatalog.Reticle Crosshair;
	public string ExecutionReticle;
	public int ShotCount = 1, ShotAmmoUse = 1;
	public int AlternatePellets, AlternateAmmo;
	public float AlternateSpeed = 1;
	public float ReloadTween;
	public string AlternateSound;
	public bool HasAlternateShot => AlternatePellets > 0 || MaximumExecutionLevel > 0;
	public Vector3 ViewOffset, FireOffset;
	public string MuzzleBone;
	public string ScopeCorner, ScopeCenter, ZoomSound;
	public float ZoomSpeed;
	public float TraceDistance, ScopedAccuracy, BotAccuracy, ProjectileSpeed, ProjectileLife;
	public Vector3 MuzzleOffset;
	public Rotation MuzzleRotation = Rotation.Identity;
	public readonly Flash[] Flashes = [new(), new()];

	public BeanBagSetup BeanBag;
	public bool UseBulletTracer;
	public Flash[] AdditionalFlashes = [];

	internal sealed class Flash
	{
		public string Texture;
		public string SpritePath => Path.ChangeExtension( Texture, "sprite" );
		public Vector2 Size, Life, Spin, SpinRate;
		public Vector2? Scale;
		public int Count = 1;
		public float Rate;
		public UnrealParticleEmitter Source;
	}

	public static FirearmData Read( Stream stream, UnrealPackage package, string owner, UnrealPackage.Export weapon )
	{
		var data = new FirearmData();
		using var r = new ExportReader( stream, package, weapon );
		r.SeekClassDefaults();
		while ( r.ReadTag( out var tag ) )
		{
			var flash = tag.ArrayIndex < data.Flashes.Length ? data.Flashes[tag.ArrayIndex] : null;
			switch ( tag.Name )
			{
				case "MFBoneName": data.MuzzleBone = r.ReadObjectName(); break;
				case "SniperReticleCorner": data.ScopeCorner = PathFor( r.ReadIndex(), "textures", ".vtex" ); break;
				case "SniperReticleCenter": data.ScopeCenter = PathFor( r.ReadIndex(), "textures", ".vtex" ); break;
				case "SniperChangeZoomSound": data.ZoomSound = PathFor( r.ReadIndex(), "sounds", ".vsnd" ); break;
				case "WeaponSpeedZoom": data.ZoomSpeed = r.ReadSingle(); break;
				case "ZoomedTraceAccuracy": data.ScopedAccuracy = r.ReadSingle(); break;
				case "BotTraceAccuracy": data.BotAccuracy = r.ReadSingle(); break;
				case "MFRelativeLocation": data.MuzzleOffset = r.ReadVector(); break;
				case "MFTex" when flash is not null: flash.Texture = PathFor( r.ReadIndex(), "textures", ".vtex" ); break;
				case "MFSizeRange" when flash is not null: flash.Size = r.ReadRange( tag ); break;
				case "MFLifetime" when flash is not null: flash.Life = r.ReadRange( tag ); break;
				case "MFScale" when flash is not null: flash.Scale = r.ReadRange( tag ); break;
				case "MFSpinRan" when flash is not null: flash.Spin = r.ReadRange( tag ); break;
				case "MFSpinsPerSec" when flash is not null: flash.SpinRate = r.ReadRange( tag ); break;
				case "Mesh": data.ViewModel = PathFor( r.ReadIndex(), "models", ".vmdl" ); break;
				case "bAttachCat": data.AttachCat = tag.BoolValue; break;
				case "CatMesh": data.CatModel = PathFor( r.ReadIndex(), "models", ".vmdl" ); break;
				case "FireSound": data.FireSound = PathFor( r.ReadIndex(), "sounds", ".vsnd" ); break;
				case "LeverSound": data.LeverSound = package.ObjectPath( r.ReadIndex(), owner ); break;
				case "PumpSound":
				case "EjectSound":
					data.ActionNotify = tag.Name == "PumpSound" ? "Notify_Pump" : "Notify_Eject";
					data.ActionSample = PathFor( r.ReadIndex(), "sounds", ".vsnd" );
					break;
				case "ItemName": data.Title = r.ReadName(); break;
				case "ReloadCount": data.ClipSize = r.ReadByte(); break;
				case "ExecutionCost": data.ExecutionCost = r.ReadInt32(); break;
				case "ExecutionAimTime": data.ExecutionAimTime = r.ReadSingle(); break;
				case "ExecutionReticle": data.ExecutionReticle = PathFor( r.ReadIndex(), "textures", ".vtex" ); break;
				case "ExecutionBarColor":
					uint argb = r.ReadUInt32();
					data.ExecutionBarColor = new Color32( (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24) );
					break;
				case "MaxExecutionLevel": data.MaximumExecutionLevel = r.ReadInt32(); break;
				case "ExecutionKillGain": data.ExecutionKillGain = r.ReadInt32(); break;
				case "ShotAmmoUse": data.ShotAmmoUse = r.ReadInt32(); break;
				case "ShotCountMaxForNotify": data.ShotCount = r.ReadInt32(); break;
				case "AltShotCountMaxForNotify": data.AlternatePellets = r.ReadInt32(); break;
				case "AltShotAmmoUse": data.AlternateAmmo = r.ReadInt32(); break;
				case "WeaponSpeedShoot2": data.AlternateSpeed = r.ReadSingle(); break;
				case "AltFireSound": data.AlternateSound = PathFor( r.ReadIndex(), "sounds", ".vsnd" ); break;
				case "WeaponSpeedIdle": data.IdleSpeed = r.ReadSingle(); break;
				case "ActualFireRate": data.FireRate = r.ReadSingle(); break;
				case "WeaponSpeedShoot1": data.ShootSpeed = r.ReadSingle(); break;
				case "WeaponSpeedShoot1Rand": data.ShootSpeedVariation = r.ReadSingle(); break;
				case "SPAccuracy": data.SinglePlayerAccuracy = r.ReadSingle(); break;
				case "TraceAccuracy": data.Accuracy = r.ReadSingle(); break;
				case "WeaponSpeedLoad": data.DrawSpeed = r.ReadSingle(); break;
				case "WeaponSpeedReload": data.ReloadSpeed = r.ReadSingle(); break;
				case "Skins": data.Skins = Base.SkinLoader.Read( r, tag, package, owner ); break;
			}
			if ( stream.Position > tag.End ) throw new InvalidDataException( "Invalid weapon property." );
			stream.Position = tag.End;
		}
		if ( stream.Position != r.End ) throw new InvalidDataException( "Unexpected data after class defaults." );
		return data;

		string PathFor( int reference, string directory, string extension ) =>
			$"{directory}/{package.ObjectPath( reference, owner )}{extension}";
	}
}
