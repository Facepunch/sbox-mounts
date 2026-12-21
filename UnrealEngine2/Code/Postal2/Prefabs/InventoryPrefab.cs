using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal abstract record WeaponSetup
{
	public abstract Weapon Create( GameObject root, string mount );

	protected static Weapon.SpeechLine LoadSpeech( string mount, string path )
	{
		var duration = ((Base.GameMount)Sandbox.Mounting.Directory.Get( mount )).ReadSampleDuration( path );
		return new( $"mount://{mount}/sounds/{path}.vsnd", duration );
	}
}

internal sealed class InventoryPrefab( string title, string mesh, string[] skins, string viewPath, Vector3 offset, string worldPath ) : ResourceLoader<GameMount>
{
	public Weapon.ViewMotion Motion { get; init; }
	public WeaponCatalog.Reticle Crosshair { get; init; }
	public EquipSounds EquipSounds { get; init; }
	public string Icon { get; init; }
	public int? MultiplayerPickupAmmo { get; init; }
	public bool MagazineOnlyPickup { get; init; }
	public Weapon.SightThreat Threat { get; init; }
	public bool CanBlockMelee { get; init; }
	public bool BumpStartsFight { get; init; }
	public int Slot { get; init; }
	public Weapon.ZombieGrabSettings ZombieGrab { get; init; }
	public string FetchAnimalClass { get; init; }
	public bool CanDrop { get; init; } = true;
	public bool CanDropMultiplayer { get; init; } = true;
	public CatSilencer Silencer { get; init; }
	public WeaponSetup Setup { get; init; }

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "Group", Host.Title );
		string path = string.IsNullOrEmpty( mesh ) ? null : $"mount://{Host.Ident}/models/{mesh}.vmdl";
		if ( path is not null ) builder.WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var weapon = Setup?.Create( root, Host.Ident ) ?? root.AddComponent<InventoryWeapon>();
			if ( weapon is CatWeapon catWeapon ) Silencer?.Apply( catWeapon, Host.Ident );
			if ( weapon is BystanderRequest request ) request.PlayerViewCone = Host.PlayerViewCone;
			if ( weapon is Firearm firearm ) firearm.GunshotRange = Host.GunshotRange;
			weapon.Motion = Motion;
			Crosshair.Apply( weapon, Host.Ident );
			weapon.Threat = Threat;
			weapon.CanBlockMelee = CanBlockMelee;
			weapon.BumpStartsFight = BumpStartsFight;
			weapon.MultiplayerPickupAmmo = MultiplayerPickupAmmo;
			weapon.MagazineOnlyPickup = MagazineOnlyPickup;
			weapon.FetchAnimalClass = FetchAnimalClass;
			weapon.ZombieGrab = ZombieGrab;
			weapon.CanDrop = CanDrop;
			weapon.CanDropMultiplayer = CanDropMultiplayer;
			weapon.DisplayName = title;
			EquipSounds.Apply( weapon, Host.Ident );
			weapon.PreferredSlot = Slot;
			if ( !string.IsNullOrEmpty( Icon ) ) weapon.DisplayIcon = Texture.Load( $"mount://{Host.Ident}/textures/{Icon}.vtex" );
			weapon.UsableByNpcs = Setup is MeleeSetup or SelectFireSetup or ThrowableSetup { CowHead: null } or GrenadeSetup { NpcCharge: not null };
			if ( worldPath is not null ) weapon.WorldModelPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{worldPath}" );
			if ( viewPath is not null )
			{
				weapon.ViewModelPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{viewPath}" );
				weapon.ViewOffset = offset;
			}
			if ( path is not null && Model.Load( path ) is { IsError: false } model )
			{
				var renderer = root.AddComponent<ModelRenderer>();
				renderer.Model = model;
				weapon.PickupRenderer = renderer;
				Base.ModelSkins.Apply( renderer, Host.Ident, skins );
				var collider = root.AddComponent<BoxCollider>();
				collider.Center = model.Bounds.Center;
				collider.Scale = model.Bounds.Size;
				root.AddComponent<Rigidbody>();
			}
		}
		return builder.Create();
	}
}
