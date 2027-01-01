using System;
using Sandbox;
using Sandbox.Mounting;


namespace BlakeStone;

internal sealed class CatalogueSprite( int page ) : ResourceLoader<BlakeStoneMount>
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

internal sealed class ItemPrefab( int index, string title ) : ResourceLoader<BlakeStoneMount>
{
	PrefabFile prefab;
	internal static void Register( MountContext context )
	{
		static void Item( MountContext context, int id, string path, string label )
		{
			var (_, page) = Placement.Lookup( id );
			context.Add( ResourceType.GameResource, $"catalogue/{page}.sprite", new CatalogueSprite( page ) );
			var loader = new ItemPrefab( id, label );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"items/{path}", loader );
		}
		Item( context, 0, "waterpuddle", "Water Puddle" );
		Item( context, 29, "firstaid", "First Aid Kit" );
		Item( context, 40, "water", "Water Bowl" );
		Item( context, 42, "chicken", "Chicken Leg" );
		Item( context, 44, "ham", "Ham" );
		Item( context, 75, "candybar", "Candy Bar" );
		Item( context, 76, "sandwich", "Sandwich" );
		Item( context, 26, "clip", "Charge Unit" );
		Item( context, 31, "clip2", "Big Charge Pack" );
		Item( context, 24, "pistol", "Pistol" );
		Item( context, 27, "burstrifle", "Auto-Burst Rifle" );
		Item( context, 28, "ioncannon", "Particle Charged ION Cannon" );
		Item( context, 46, "grenade", "Grenade Launcher" );
		Item( context, 32, "key_red", "Red Access Card" );
		Item( context, 33, "key_yellow", "Yellow Access Card" );
		Item( context, 34, "key_green", "Green Access Card" );
		Item( context, 35, "key_blue", "Blue Access Card" );
		Item( context, 36, "key_gold", "Gold Access Card" );
		Item( context, 62, "moneybag", "Money Bag" );
		Item( context, 63, "loot", "Loot" );
		Item( context, 64, "gold", "Gold" );
		Item( context, 65, "bonus", "Bonus" );
		Item( context, 84, "gold3", "Gold (750pt)" );
		Item( context, 85, "gold2", "Gold (500pt)" );
		Item( context, 86, "gold1", "Gold (250pt)" );
		Item( context, 108, "coin", "Food Token" );
		Item( context, 109, "coin5", "Food Tokens (x5)" );
	}

	internal static (int Left, int Right, int Top, int Bottom) Bounds( ReadOnlySpan<byte> rgba )
	{
		int l = 64, r = 0, t = 64, b = 0;
		for ( int i = 0; i < 4096; i++ )
		{
			if ( rgba[4 * i + 3] == 0 ) continue;
			l = Math.Min( l, i % 64 ); r = Math.Max( r, i % 64 );
			t = Math.Min( t, i / 64 ); b = Math.Max( b, i / 64 );
		}
		return (l, r, t, b);
	}

	internal static SpriteRenderer CatalogueImage( GameObject obj, int page, bool actor = false )
	{
		var view = obj.AddComponent<SpriteRenderer>();
		view.Sprite = GameResource.Load<Sprite>( $"mount://bstone/catalogue/{page}.sprite" );
		view.Size = actor ? new Vector2( 56 * Floor.Height / 72, Floor.Height ) : new Vector2( 52 * Floor.Height / 72 );
		view.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		view.Billboard = SpriteRenderer.BillboardMode.YOnly;
		view.Shadows = view.Lighting = false;
		view.Opaque = true;
		return view;
	}

	internal static void Preview( GameObject obj, BlakeStoneMount mount, int page, bool actor = false )
	{
		var pictures = mount.Pictures;
		var view = CatalogueImage( obj, page, actor );
		float scale = view.Size.y / 64;
		// Frame the nontransparent source pixels. Sandbox supplies the menu tile.
		Span<byte> rgba = stackalloc byte[64 * 64 * 4];
		pictures.WriteRgba( pictures.SpriteStart + page, rgba );
		var (l, r, t, b) = Bounds( rgba );
		var rot = Rotation.FromYaw( 180 );
		var centre = rot.Right * ((l + r + 1) * .5f - 32) * (view.Size.x / 64) + Vector3.Up * (64 - (t + b + 1) * .5f) * scale;
		float distance = Math.Max( (r - l + 1) * view.Size.x / 64, (b - t + 1) * scale ) * .55f / MathF.Tan( MathF.PI / 24 );
		var camera = new GameObject( obj, true, "Thumbnail" ) { LocalRotation = rot, LocalPosition = centre - rot.Forward * distance };
		camera.AddComponent<ThumbnailCamera>().FieldOfView = 15;
	}

	protected override object Load()
	{
		if ( IsShutdown ) return null;
		if ( Host?.Pictures == null ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title );
			Preview( go, Host, Placement.Lookup( index ).Item2 );
			var item = go.AddComponent<BlakeObject>();
			item.Index = index;
			item.Catalogue = true;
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
