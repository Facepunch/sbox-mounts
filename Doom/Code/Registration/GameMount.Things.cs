using Doom.LegacyOfRust;
using Doom.Wad;
using System;

namespace Doom;

partial class GameMount
{
	private readonly Dictionary<(WadStack, int), string> thingPrefabs = [];
	private readonly HashSet<(int Id, System.Type Replacement, string Ammo)> menuThings = [];

	internal string ThingPrefab( WadStack stack, int id ) => thingPrefabs.GetValueOrDefault( (stack, id) );

	private void RegisterThings( MountContext context, WadStack stack, Lazy<Palette> palette )
	{
		var wad = stack.Primary;
		var baseWad = stack.Wads[^1];
		bool customPickupSound = stack.FindSound( "DSITEMUP", out var soundOwner ) is not null && soundOwner != baseWad;
		// The starting weapons have no map editor numbers or pickup sprites.
		foreach ( var definition in ThingTable.Values.Concat( stack.Decorations.Values ).Concat( StarterWeapon.Types ).Concat( Projectile.Types ).Append( SpawnCube.Cube ).Append( SpawnCube.Fire ).Append( BrainExplosion.Type ).Append( FlameAttack.Flame ).Append( TeleportDestination.Fog ) )
		{
			var type = stack.Patch.Pickup( definition );
			var frames = ReadFrames( stack, type.Sprite, type.Frames );
			if ( type.Sprite is not null && frames is null ) continue;
			var death = type.Death is { } d ? ReadFrames( stack, d.Sprite, d.Frames, frameSprites: d.FrameSprites ) : null;
			bool decoration = stack.Decorations.ContainsKey( type.Id );
			var views = frames is not null && (decoration || type.Category is ThingCategory.Monster or ThingCategory.Projectile) ? ReadViews( stack, type, frames ) : null;
			var idle = views is null ? frames : views.SelectMany( v => v ).ToArray();
			SpriteFrame[] all = death is null ? idle : [.. idle, .. death];
			bool localSprite = frames is not null && (type != definition || decoration || wad == baseWad || palette != baseWad.FirstPalette
				|| all.Any( frame => frame.Patch.Lump.Wad != baseWad ));
			var spriteOwner = localSprite ? wad : baseWad;
			// Pickups and barrels also resolve sounds or first-person artwork through this stack.
			bool localAmmo = AmmoPools.Pickup( type.Id, stack.Ammo ) is { } pickup && (customPickupSound || pickup.Pool.Directory != "ammo");
			bool localPrefab = decoration || type == BreakableLamp.Type || localSprite || localAmmo || SupplyPickup.HandlesPowerup( type.Id ) || type == SpawnCube.Cube || type.Id is 8 or 72 or 88 or 89 || MonsterDefinition.Find( type.Id ) is not null || type.Category is ThingCategory.Projectile or ThingCategory.Weapon or ThingCategory.Key or ThingCategory.Health or ThingCategory.Armor
				|| type.Flags.HasFlag( ThingTypeFlags.Explosive );
			var prefabOwner = localPrefab ? wad : baseWad;
			var prefabPath = ThingPrefabPath( prefabOwner.Name, type );
			if ( prefabOwner != wad )
			{
				thingPrefabs.Add( (stack, type.Id), Url( prefabPath ) );
				continue;
			}

			Lazy<SpriteCanvas> canvas = frames is null ? null : new( () => SpriteCanvas.ForThing( type, idle, all ) );
			if ( localSprite )
				RegisterSprite( context, wad.Name, type, palette, canvas, views ?? [frames], death );

			var prefab = new ThingPrefabLoader( stack, type, frames, canvas, frames is null ? null : Url( ThingSpritePath( spriteOwner.Name, type ) ) );
			var tag = type.Category switch
			{
				ThingCategory.Weapon => "weapon",
				ThingCategory.Monster when MonsterDefinition.Find( type.Id ) is not null => "npc",
				ThingCategory.Ammo or ThingCategory.Health or ThingCategory.Armor or ThingCategory.Key => "item",
				ThingCategory.Powerup when SupplyPickup.HandlesPowerup( type.Id ) => "item",
				_ => null
			};
			if ( tag is not null )
			{
				var id = type.Category == ThingCategory.Monster ? Actors.SpawnMenuId( type.Id ) : type.Id;
				var replacement = type.Category == ThingCategory.Weapon ? ThingPrefabLoader.WeaponReplacement( stack, id ) : null;
				var ammo = type.Category == ThingCategory.Ammo ? AmmoPools.PickupVariant( id, stack.Ammo ) : null;
				if ( menuThings.Add( (id, replacement, ammo) ) ) prefab.Tags.Add( tag );
			}
			context.Add( ResourceType.PrefabFile, prefabPath, prefab );
			thingPrefabs.Add( (stack, type.Id), prefab.Path );
		}
	}

	private static void RegisterSprite( MountContext context, string wad, ThingType type, Lazy<Palette> palette,
		Lazy<SpriteCanvas> canvas, SpriteFrame[][] views, SpriteFrame[] death )
	{
		var textures = new Dictionary<(string Lump, bool Flipped), string>();
		string FramePath( MountContext mount, SpriteFrame frame )
		{
			var key = (frame.Patch.Name, frame.Flipped);
			if ( textures.TryGetValue( key, out var path ) ) return path;

			var texture = new SpriteFrameTextureLoader( palette, frame, canvas, type.Id == 58 );
			mount.Add( ResourceType.Texture, ThingFramePath( wad, type, frame.Patch.Name, frame.Flipped ), texture );
			return textures[key] = texture.Path;
		}

		string[] Paths( MountContext mount, SpriteFrame[] sequence )
		{
			var paths = new string[sequence.Length];
			for ( int i = 0; i < paths.Length; i++ )
				paths[i] = FramePath( mount, sequence[i] );
			return paths;
		}

		var animations = new string[views.Length][];
		for ( int i = 0; i < views.Length; i++ )
			animations[i] = Paths( context, views[i] );
		var sprite = new SpriteLoader( type, animations, death is null ? null : Paths( context, death ), canvas );
		context.Add( ResourceType.GameResource, ThingSpritePath( wad, type ), sprite );
	}

	private static SpriteFrame[][] ReadViews( WadStack stack, ThingType type, SpriteFrame[] front )
	{
		var views = new SpriteFrame[8][];
		views[0] = front;
		bool directional = false;
		for ( int i = 1; i < views.Length; i++ )
		{
			views[i] = ReadFrames( stack, type.Sprite, type.Frames, i + 1 ) ?? front;
			directional |= !views[i].SequenceEqual( front );
		}
		return directional ? views : null;
	}

	private static SpriteFrame[] ReadFrames( WadStack stack, string sprite, string letters, int rotation = 1, string[] frameSprites = null )
	{
		if ( sprite is null ) return null;
		var frames = new SpriteFrame[letters.Length];
		for ( int i = 0; i < frames.Length; i++ )
			if ( !stack.TryFindSpriteFrame( frameSprites is not null && i < frameSprites.Length ? frameSprites[i] : sprite, letters[i], rotation, out frames[i] ) ) return null;
		return frames;
	}
}
