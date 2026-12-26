using Sandbox;
using Sandbox.Mounting;

namespace Wolf3D;

internal sealed class HudPage( int number ) : ResourceLoader<WolfMount>
{
	protected override object Load()
	{
		if ( IsShutdown || Host?.GraphicsArchive is not { } archive ) return null;
		var (w, h, pixels) = archive.Picture( number );
		var source = Host.Pictures;
		return Texture.Create( w, h ).WithName( Path ).WithPixelSource( rgba =>
		{
			for ( int i = 0; i < pixels.Length; i++ ) source.WriteColor( pixels[i], rgba.Slice( i * 4, 4 ) );
		} ).Finish();
	}
}

internal sealed class WeaponPrefab( int rank ) : ResourceLoader<WolfMount>
{
	PrefabFile prefab;
	protected override object Load()
	{
		if ( IsShutdown ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			string title = rank switch { 0 => "Knife", 1 => "Pistol", 2 => "Machine Gun", _ => "Chaingun" };
			var obj = new GameObject( true, "Wolf3D " + title );
			var gun = obj.AddComponent<WolfGun>();
			gun.Tier = rank;
			gun.FromSpear = Host.Game == Edition.Spear;
			gun.DisplayName = title;
			gun.PreferredSlot = rank;
			gun.HoldType = rank == 0 ? "melee" : rank == 1 ? "pistol" : "rifle";
			gun.UsesClips = gun.UsesAmmo = false;
			gun.PrimaryAutomatic = rank >= 2;
			gun.UsableByNpcs = true;
			int burst = rank switch { 3 => 64, 2 => 32, _ => 1 };
			var usage = new BaseCombatWeapon.NpcUsage
			{
				CanBePickedUp = true,
				BurstMin = burst,
				BurstMax = burst,
				RestMin = 0,
				RestMax = 0,
				SpreadScale = 0
			};
			if ( rank == 0 ) usage.MaxRange = 144;
			gun.Npc = usage;
			gun.PrimaryDelay = (rank == 3 ? 6 : rank == 2 ? 12 : 24) / 70f;
			int page = (gun.FromSpear ? 403 : 418) + rank * 5;
			gun.DisplayIcon = Texture.Load( $"mount://{Host.Ident}/sprites/{page:D3}.vtex", false );
			// The weapon is the physical pickup. BaseCombatWeapon owns its transition
			// into inventory. Map bonuses still use the separate sprite prefab.
			var model = Model.Load( $"mount://{Host.Ident}/held/{rank}.vmdl" );
			var bounds = model.Bounds;
			var art = new GameObject( obj, true, "Weapon voxels" ) { LocalPosition = -bounds.Center };
			gun.PickupArt = art.AddComponent<ModelRenderer>();
			gun.PickupArt.Model = model;
			obj.AddComponent<BoxCollider>().Scale = bounds.Size;
			var touch = obj.AddComponent<BoxCollider>();
			touch.IsTrigger = true;
			touch.Scale = new Vector3( 32, 32, 56 );
			obj.AddComponent<Rigidbody>();
			var camera = new GameObject( obj, true, "Thumbnail" )
			{
				LocalPosition = Vector3.Left * (bounds.Size.x * 4.2f),
				LocalRotation = Rotation.LookAt( Vector3.Right, Vector3.Up )
			};
			camera.AddComponent<ThumbnailCamera>().FieldOfView = 15;
			builder.WithMetadata( "Title", title );
		}
		return prefab = builder.Create();
	}
	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
