using Sandbox;
using Sandbox.Npcs;
using System;
using System.Linq;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed class BlakeObject : Component
{
	[Property] public BlakeWorld World { get; set; }
	[Property] public bool Catalogue { get; set; }
	[Property] public int Index { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Changed ) )] public bool Taken { get; internal set; }
	[Property] public bool RuntimeDrop { get; set; }
	internal bool OptionalDrop;
	SpriteRenderer image;

	internal void Collect()
	{
		Taken = true;
		if ( Catalogue || RuntimeDrop ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost && World.IsValid() && Placement.Lookup( Index ).Kind == StaticKind.Bonus &&
			World.Bonuses.Remove( this ) && Catalogue && Supplies.Weapon( Index ) >= 0 )
			World.catalogueWeapons--;
	}

	void Changed( bool old, bool taken )
	{
		if ( image.IsValid() ) image.Enabled = !taken;
	}

	protected override void OnStart()
	{
		var (kind, page) = Placement.Lookup( Index );
		// Authored objects and drops are children of Floor state. Pasting
		// just the pickup must not claim the original's place in that list.
		if ( !World.IsValid() || GameObject.Parent != World.GameObject )
		{
			Catalogue = kind == StaticKind.Bonus;
			if ( Networking.IsHost )
			{
				if ( kind == StaticKind.None ) { GameObject.Destroy(); return; }
				GameObject.Tags.Add( "removable" );
				World = BlakeWorld.ForInventory( this );
			}
			if ( !Catalogue && !World.IsValid() ) World = Scene.GetAllComponents<BlakeWorld>().FirstOrDefault();
		}
		if ( Catalogue )
		{
			if ( !Application.IsHeadless )
			{
				image = GetComponent<SpriteRenderer>( true );
				if ( !image.IsValid() )
				{
					image = ItemPrefab.CatalogueImage( GameObject, page );
					image.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
				}
				image.Enabled = !Taken;
			}
			if ( Networking.IsHost )
			{
				World.Bonuses.Add( this );
				if ( Supplies.Weapon( Index ) >= 0 ) World.catalogueWeapons++;
			}
			return;
		}
		if ( Taken || Application.IsHeadless || !World.IsValid() ) return;
		float size = (kind == StaticKind.Bonus ? 52 : 64) * Height / 72;
		var visual = GameObject;
		if ( RuntimeDrop )
		{
			visual = new GameObject( GameObject, true, "Dropped pickup sprite" ) { NetworkMode = NetworkMode.Never };
			visual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			visual.AddComponent<DropSpriteDepth>();
		}
		image = World.Billboard( visual, size, size );
		image.Sprite = World.Image( page );
	}
}

// The corpse and its pickup share XY. Keep collision and collection at the source position.
public sealed class DropSpriteDepth : Component
{
	protected override void OnPreRender()
	{
		if ( !Scene.Camera.IsValid() || !GameObject.Parent.IsValid() ) return;
		var back = -Scene.Camera.WorldRotation.Forward.WithZ( 0 );
		WorldPosition = GameObject.Parent.WorldPosition + back.Normal * .25f;
	}
}

public sealed partial class BlakeWorld
{
	internal SpriteRenderer Billboard( GameObject go, float width, float height )
	{
		var image = go.AddComponent<SpriteRenderer>( false );
		image.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		image.Size = new Vector2( width, height );
		image.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		image.Billboard = SpriteRenderer.BillboardMode.YOnly;
		image.Opaque = true;
		image.Shadows = false;
		image.Lighting = false;
		image.Enabled = true;
		return image;
	}

	[ConVar( "bstone.difficulty", ConVarFlags.Server | ConVarFlags.Replicated | ConVarFlags.GameSetting,
		Help = "Difficulty for new Blake Stone levels, from 0 (baby) through 3 (hard)." )]
	public static int Difficulty { get; set; } = 3;
	[Sync( SyncFlags.FromHost )] public int Cards { get; private set; }
	[Property] public List<BlakeObject> Bonuses { get; set; } = [];
	readonly Dictionary<int, Sprite> sprites = [];

	internal Sprite Image( int page )
	{
		if ( sprites.TryGetValue( page, out var image ) ) return image;
		image = new Sprite();
		image.Animations.Clear();
		image.Animations.Add( new Sprite.Animation
		{
			Name = "idle",
			Origin = new Vector2( .5f, 1 ),
			FrameRate = 0,
			Frames = [new Sprite.Frame { Texture = Texture.Load( $"mount://bstone/sprites/{page:D3}.vtex", false ) }]
		} );
		return sprites[page] = image;
	}

	internal void Spend( int card ) => Cards &= ~card;

	readonly Dictionary<Connection, BaseInventoryComponent> joined = [];

	internal int catalogueWeapons;
	internal BaseInventoryComponent Granting { get; private set; }
	bool Give( BaseInventoryComponent bag, int rank )
	{
		if ( BlakeGun.Find( bag, rank ).IsValid() ) return true;
		var previous = Granting;
		Granting = bag;
		try { return bag.Pickup( $"mount://bstone/weapons/{rank}.prefab", bag.GetSlot( rank ).IsValid() ? -1 : rank ) is BlakeGun; }
		finally { Granting = previous; }
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( resume != null ) ResumeFloor();
		ScanNpcs();
		StepProjectiles();
		if ( !Portable )
		{
			if ( Areas == null ) return;
			StepOutlets();
			StepEncounter();
			CheckExtraction();
			if ( Moving.IsValid() ) Moving.Step();
		}
		else if ( Bonuses.Count == 0 && Actors.Count == 0 ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var owner = player.Network.Owner ?? Connection.Local;
			if ( owner == null ) continue;
			if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } vitals )
			{
				if ( players.TryGetValue( owner, out var dead ) ) dead.Previous = (-1, -1);
				continue;
			}
			BlakeGunfireListener.Attach( player.GameObject, this );
			if ( Portable && Bonuses.Count == 0 ) continue;
			var kit = Inventory( owner );
			var bag = player.GetComponent<BaseInventoryComponent>();
			if ( !Portable && bag.IsValid() && (!joined.TryGetValue( owner, out var previous ) || previous != bag) )
			{
				joined[owner] = bag;
				kit.Previous = (-1, -1);
				kit.SentTokens = -1;
				kit = Arrive( owner, bag, vitals, kit );
				RecomputeAreas();
			}
			if ( !Portable )
			{
				CheckTrigger( player, kit );
				Interrogate( player, kit );
			}
			float reach = player.BodyRadius + 16;
			for ( int i = 0; i < Bonuses.Count; i++ )
			{
				var item = Bonuses[i];
				if ( !item.IsValid() || item.GameObject.IsDestroyed || item.Taken ) continue;
				var delta = item.WorldPosition - player.WorldPosition;
				if ( MathF.Abs( delta.x ) > reach || MathF.Abs( delta.y ) > reach || delta.z < -32 || delta.z > player.BodyHeight ) continue;
				int rank = Supplies.Weapon( item.Index );
				if ( rank >= 0 && (!bag.IsValid() || !Give( bag, rank )) ) continue;
				int hp = (int)vitals.Health, cards = Cards, lives = kit.Lives;
				int roll = item.Index == 31 && kit.Charge < 100 ? Game.Random.Int( 0, 7 ) : 0;
				int cue = kit.Collect( item.Index, ref hp, ref cards, roll );
				if ( cue < 0 ) continue;
				item.Collect();
				Stats.Points += Supplies.Points( item.Index );
				if ( hp != (int)vitals.Health ) vitals.Health = hp;
				if ( cards != Cards ) Cards = cards;
				if ( lives != kit.Lives ) PlayCue( 64 + 41, player.WorldPosition );
				PlayCue( 64 + cue, player.WorldPosition );
			}
			if ( kit.SentTokens != kit.Tokens )
			{
				kit.SentTokens = kit.Tokens;
				using ( Rpc.FilterInclude( owner ) ) ReceiveTokens( kit.Tokens );
			}
		}
		if ( catalogueWeapons == 0 ) return;
		for ( int i = Bonuses.Count - 1; i >= 0; i-- )
		{
			var item = Bonuses[i];
			if ( !item.IsValid() || !item.Catalogue || item.Taken ) continue;
			int rank = Supplies.Weapon( item.Index );
			if ( rank < 0 ) continue;
			var bounds = new BBox( item.WorldPosition + new Vector3( -16, -16, 0 ), item.WorldPosition + new Vector3( 16, 16, 32 ) );
			foreach ( var npc in Scene.GetAllComponents<BaseCombatNpc>() )
			{
				if ( npc.Health <= 0 || !npc.Inventory.IsValid() || !npc.GameObject.GetBounds().Overlaps( bounds ) ||
					BlakeGun.Find( npc.Inventory, rank ).IsValid() ) continue;
				if ( !Give( npc.Inventory, rank ) ) continue;
				npc.Inventory.Switch( BlakeGun.Find( npc.Inventory, rank ), false );
				item.Collect();
				break;
			}
		}
	}
}
