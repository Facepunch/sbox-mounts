using System;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using Kind = Wolf3D.DosWorld.Kind;

namespace Wolf3D;

internal sealed class CatalogueSprite( int page ) : ResourceLoader<WolfMount>
{
	protected override object Load()
	{
		if ( IsShutdown ) return null;
		var sprite = new Sprite();
		sprite.Animations.Clear();
		sprite.Animations.Add( new Sprite.Animation
		{
			Name = "idle",
			Origin = new Vector2( .5f, 1 ),
			FrameRate = 0,
			Frames = [new Sprite.Frame { Texture = Texture.Load( $"mount://{Host.Ident}/sprites/{page:D3}.vtex", false ) }]
		} );
		return sprite;
	}
}

// Sandbox groups mounted spawn entries by ident. Keep the original resources
// addressable for saved scenes and loadouts. Only the menu tags change.
public abstract partial class WolfMount
{
	readonly System.Collections.Generic.List<(ResourceLoader<WolfMount> Loader, string Tag, bool Guest)> entries = [];
	static readonly object catalogueLock = new();
	bool indexed;

	internal void MenuEntry( ResourceLoader<WolfMount> loader, string tag, bool guest = false )
	{
		if ( Game == Edition.Wolf && !guest ) loader.Tags.Add( tag );
		else entries.Add( (loader, tag, guest) );
	}

	internal void ShowCatalogue() => SetCatalogue( true );
	void HideCatalogue() => SetCatalogue( false );
	void SetCatalogue( bool ready )
	{
		lock ( catalogueLock )
		{
			if ( indexed == ready )
			{
				// A failed index may have collected entries before publication.
				if ( !ready ) entries.Clear();
				return;
			}
			indexed = ready;
			var wolf = Game == Edition.Wolf ? this : Directory.Get( "wolf3d" ) as WolfMount;
			var spear = Game == Edition.Spear ? this : Directory.Get( "spear" ) as WolfMount;
			bool combined = wolf?.indexed == true && spear?.indexed == true;
			void Refresh( WolfMount mount )
			{
				if ( mount?.indexed != true ) return;
				foreach ( var entry in mount.entries )
				{
					if ( entry.Guest == combined ) entry.Loader.Tags.Add( entry.Tag );
					else entry.Loader.Tags.Remove( entry.Tag );
				}
			}
			Refresh( wolf );
			Refresh( spear );
			if ( !ready ) entries.Clear();
		}
	}
}

internal sealed class CataloguePrefab( int item, string title, bool guest = false ) : ResourceLoader<WolfMount>
{
	PrefabFile prefab;
	internal static void Register( MountContext context, bool spear, WolfMount owner )
	{
		// cl_wolf3d_spawnicons.lua. Both clip sizes share the same art.
		(int id, string path, string title)[] pickups = [
			(26,"ammo","Ammo Clip"),(52,"small_clip","Small Ammo Clip"),
			(27,"machine_gun","Machine Gun Pickup"),(28,"chaingun","Chaingun Pickup"),
			(29,"cross","Cross (Treasure)"),(30,"chalice","Chalice (Treasure)"),
			(31,"bible","Bible (Treasure)"),(32,"crown","Crown (Treasure)"),
			(33,"extra_life","Extra Life (1-Up)"),(25,"first_aid","First Aid Kit"),
			(24,"food","Food"),(6,"dog_food","Dog Food (Bad Food)"),(34,"gibs","Gibs"),
			(20,"gold_key","Gold Key"),(21,"silver_key","Silver Key")];
		pickups = [.. pickups, (49, "ammo_box", "Ammo Box")];
		static void SpritePage( MountContext context, int page ) => context.Add( ResourceType.GameResource, $"catalogue/{page}.sprite", new CatalogueSprite( page ) );
		// wolf3d_npc_spawnmenu.lua declaration order for grunts, sortOrder for bosses.
		// Keep DOS enum values stable. Sandbox sorts the displayed titles independently.
		ReadOnlySpan<Kind> roster = [
			Kind.Guard, Kind.Dog, Kind.SS, Kind.Officer, Kind.Mutant,
			Kind.Hans, Kind.Schabbs, Kind.FakeHitler, Kind.Hitler, Kind.HitlerReal,
			Kind.Giftmacher, Kind.Gretel, Kind.Fatface, Kind.Trans, Kind.Wilhelm,
			Kind.Ubermutant, Kind.DeathKnight, Kind.Spectre, Kind.Angel,
			Kind.Blinky, Kind.Clyde, Kind.Pinky, Kind.Inky
		];
		foreach ( var kind in roster )
		{
			bool shared = kind is DosWorld.Kind.Guard or DosWorld.Kind.Officer or DosWorld.Kind.SS or DosWorld.Kind.Dog or DosWorld.Kind.Mutant;
			if ( spear && !shared && kind < DosWorld.Kind.Trans ) continue;
			bool alias = !spear && kind >= DosWorld.Kind.Trans;
			var def = DosWorld.Profile( kind );
			if ( !alias ) SpritePage( context, def.Stand + (spear && shared ? 4 : 0) );
			var actor = new CataloguePrefab( -1 - (int)kind, def.Name, alias );
			// gmWolf3d marks the four maze ghosts non-spawnable. Keep their
			// prefab paths available without advertising them in the NPC menu.
			if ( kind is < DosWorld.Kind.Blinky or > DosWorld.Kind.Inky )
				owner.MenuEntry( actor, "npc", alias );
			context.Add( ResourceType.PrefabFile, $"npcs/{(kind == DosWorld.Kind.HitlerReal ? "hitler_real" : kind.ToString().ToLowerInvariant())}", actor );
		}
		foreach ( var (id, path, name) in pickups )
		{
			bool alias = !spear && id == 49;
			if ( id != 52 && !alias ) SpritePage( context, id + 2 );
			var loader = new CataloguePrefab( id, name, alias );
			owner.MenuEntry( loader, "item", alias );
			context.Add( ResourceType.PrefabFile, $"items/{path}", loader );
		}
	}

	internal static void Preview( GameObject obj, WolfMount mount, int page )
	{
		var pictures = mount.Pictures;
		const float scale = ClassicMap.Height / 72;
		var view = obj.AddComponent<SpriteRenderer>();
		view.Sprite = GameResource.Load<Sprite>( $"mount://{mount.Ident}/catalogue/{page}.sprite" );
		view.Size = new Vector2( 64 * scale );
		view.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		view.Billboard = SpriteRenderer.BillboardMode.YOnly;
		view.Shadows = view.Lighting = false;
		view.Opaque = true;
		// Frame the nontransparent source pixels. Sandbox supplies the menu tile.
		Span<byte> rgba = stackalloc byte[64 * 64 * 4];
		pictures.WriteRgba( pictures.SpriteStart + page, rgba );
		int l = 64, r = 0, t = 64, b = 0;
		for ( int i = 0; i < 4096; i++ )
		{
			if ( rgba[4 * i + 3] == 0 ) continue;
			l = Math.Min( l, i % 64 ); r = Math.Max( r, i % 64 );
			t = Math.Min( t, i / 64 ); b = Math.Max( b, i / 64 );
		}
		var rot = Rotation.FromYaw( 180 );
		var centre = rot.Right * ((l + r + 1) * .5f - 32) * scale + Vector3.Up * (64 - (t + b + 1) * .5f) * scale;
		float distance = (Math.Max( r - l, b - t ) + 1) * scale * .55f / MathF.Tan( MathF.PI / 24 );
		var camera = new GameObject( obj, true, "Thumbnail" ) { LocalRotation = rot, LocalPosition = centre - rot.Forward * distance };
		camera.AddComponent<ThumbnailCamera>().FieldOfView = 15;
	}

	protected override object Load()
	{
		if ( IsShutdown ) return null;
		var source = guest ? Directory.Get( "spear" ) as WolfMount : Host;
		if ( source?.Pictures == null ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var obj = new GameObject( true, title );
			if ( item < 0 )
			{
				var kind = (DosWorld.Kind)(-item - 1);
				Preview( obj, source, DosWorld.Profile( kind ).Stand + (source.Game == Edition.Spear && kind < DosWorld.Kind.Trans ? 4 : 0) );
				var npc = WolfWorld.BuildEnemy( obj, kind, -1 );
				npc.FromSpear = source.Game == Edition.Spear;
			}
			else
			{
				Preview( obj, source, item == 52 ? 28 : item + 2 );
				var bonus = obj.AddComponent<WolfBonus>();
				bonus.Catalogue = true;
				bonus.FromSpear = source.Game == Edition.Spear;
				bonus.Item = item;
			}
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

public sealed partial class WolfWorld
{
	[Property] public bool Portable { get; set; }

	internal static WolfWorld ForInventory( Component source, bool spear )
	{
		var world = source.Scene.GetAllComponents<WolfWorld>().FirstOrDefault();
		if ( world.IsValid() ) return world;
		var root = new GameObject( false, "Wolf3D inventory" );
		world = root.AddComponent<WolfWorld>();
		world.Portable = true;
		world.Spear = spear;
		var mount = (WolfMount)Sandbox.Mounting.Directory.Get( world.MountId );
		world.GatlingDuration = mount.Audio.Duration( 38 );
		world.BulletColor = ClassicScene.Nearest( mount.Pictures, 255, 255, 190 );
		world.FlashColor = ClassicScene.Nearest( mount.Pictures, 255, 210, 120 );
		root.Enabled = true;
		root.NetworkSpawn( true, null );
		return world;
	}
}
