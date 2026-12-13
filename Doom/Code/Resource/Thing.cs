using Doom.LegacyOfRust;
using System;
using Doom.Wad;

namespace Doom;

/// <summary>
/// A thing type as a prefab: a sprite playing its spawn animation and a collision box if it's solid,
/// or a spawn point or teleport destination for things that aren't drawn. Built at the mount's
/// scale. Maps place instances and only set what depends on where they stand (sector light, tags).
/// </summary>
public sealed partial class ThingPrefabLoader( WadStack stack, ThingType type, SpriteFrame[] frames, Lazy<SpriteCanvas> bounds, string spritePath ) : ResourceLoader<GameMount>
{
	public ThingPrefabLoader( WadStack stack, ThingType type, SpriteFrame[] frames, SpriteCanvas? canvas, string spritePath )
		: this( stack, type, frames, canvas.HasValue ? new Lazy<SpriteCanvas>( canvas.Value ) : null, spritePath ) { }
	private PrefabFile _prefab;

	protected override object Load()
	{
		float scale = Host.UnitScale;
		var sprite = spritePath is null ? null : GameResource.Load<Sprite>( spritePath );

		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, type.Name );
			var title = type.Name;

			switch ( type.Category )
			{
				case ThingCategory.Ammo when type.Id == 8:
					var pack = go.AddComponent<Backpack>();
					pack.DisplayName = title = AmmoPools.PickupVariant( type.Id, stack.Ammo ) ?? "Backpack";
					pack.Supplies = stack.Ammo.Select( pool => new Backpack.Supply(
						GameResource.Load<BaseAmmoResource>( Host.Url( pool.Path ) ), pool.Clip ) ).ToArray();
					pack.PickupSound = LoadSound( "DSITEMUP" );
					break;

				case ThingCategory.Ammo when AmmoPools.Pickup( type.Id, stack.Ammo ) is { } ammo:
					var pickup = go.AddComponent<AmmoPickup>();
					pickup.PickupSound = LoadSound( "DSITEMUP" );
					pickup.AmmoType = GameResource.Load<BaseAmmoResource>( Host.Url( ammo.Pool.Path ) );
					pickup.Amount = (int)Math.Min( int.MaxValue, (long)ammo.Clips * ammo.Pool.Clip );
					pickup.DisplayName = title = AmmoPools.PickupVariant( type.Id, stack.Ammo ) ?? type.Name.Replace( '_', ' ' );
					break;

				case ThingCategory.Weapon when type.Id == StarterWeapon.Fist || Weapon.IsPickup( type.Id ):
					var gun = AddWeapon( go );
					var icon = frames is [{ Patch: var patch }, ..]
						? Host.Url( GameMount.SpritePath( patch.Lump.Wad.Name, patch.Name ), "vtex" )
						: gun.Frames.FirstOrDefault().Path;
					if ( icon is not null && Texture.Load( icon, false ) is { IsError: false } texture )
						gun.DisplayIcon = texture;
					title = gun.DisplayName;
					break;

				case ThingCategory.Decoration when type.Id == 89:
					var shooter = go.AddComponent<SpawnShooter>();
					shooter.CubePath = Host.ThingPrefab( stack, SpawnCube.Cube.Id );
					shooter.Monsters = SpawnShooter.MonsterIds.Select( id => Host.ThingPrefab( stack, id ) ).ToArray();
					shooter.UnitScale = scale;
					shooter.WakeSound = LoadSound( "DSBOSSIT" );
					shooter.SpitSound = LoadSound( "DSBOSPIT" );
					break;

				case ThingCategory.Decoration when type == SpawnCube.Cube:
					var cube = go.AddComponent<SpawnCube>();
					cube.Speed = 10 * 35 * scale;
					cube.FirePath = Host.ThingPrefab( stack, SpawnCube.Fire.Id );
					cube.TravelSound = LoadSound( "DSBOSCUB" );
					cube.ArrivalSound = LoadSound( "DSTELEPT" );
					break;

				case ThingCategory.Effect when type == BrainExplosion.Type:
					go.AddComponent<BrainExplosion>();
					break;

				case ThingCategory.Effect:
					go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = type.Frames.Length * type.Tics / 35f;
					break;

				case ThingCategory.Projectile:
					var projectile = go.AddComponent<Projectile>();
					var (speed, step, launch, impact) = type.Sprite switch
					{
						"FATB" => (10, 10, "DSSKEATK", "DSBAREXP"),
						"BFS1" => (25, 100, (string)null, "DSRXPLOD"),
						"MANF" => (20, 8, "DSFIRSHT", "DSFIRXPL"),
						"MISL" => (20, 20, "DSRLAUNC", "DSBAREXP"),
						"PLSS" or "APLS" => (25, 5, "DSPLASMA", "DSFIRXPL"),
						"BAL2" => (10, 5, "DSFIRSHT", "DSFIRXPL"),
						"BAL7" => (15, 8, "DSFIRSHT", "DSFIRXPL"),
						_ => LegacyOfRust.Projectiles.Flight( type.Sprite ) ?? (10, 3, "DSFIRSHT", "DSFIRXPL")
					};
					if ( type == Projectile.Rocket ) projectile.BlastRadius = 128 * scale;
					if ( type == Projectile.Tracer )
					{
						var trail = go.AddComponent<MissileTrail>();
						trail.SmokePath = Host.ThingPrefab( stack, Projectile.Smoke.Id );
						trail.UnitScale = scale;
					}
					if ( type == Projectile.BfgBall )
					{
						var spray = go.AddComponent<BfgSpray>();
						spray.Range = 1024 * scale;
						spray.FlashPath = Host.ThingPrefab( stack, Projectile.BfgFlash.Id );
					}
					projectile.Speed = speed * 35 * scale;
					projectile.DamageStep = step;
					projectile.ImpactDuration = type.Death.Frames.Length * type.Death.Tics / 35f;
					projectile.Radius = type.Radius * scale;
					if ( launch is not null ) projectile.LaunchSound = LoadSound( launch );
					if ( impact is not null ) projectile.ImpactSound = LoadSound( impact );
					ConfigureLegacyProjectile( go, projectile, scale );
					break;

				case ThingCategory.Powerup when SupplyPickup.HandlesPowerup( type.Id ):
				case ThingCategory.Health or ThingCategory.Armor:
					var supply = go.AddComponent<SupplyPickup>();
					supply.ThingId = type.Id;
					switch ( type.Id )
					{
						case 2013:
							supply.Amount = stack.Patch.Misc( "Soulsphere Health", 100 );
							supply.Limit = stack.Patch.Misc( "Max Soulsphere", 200 );
							break;
						case 2014: supply.Limit = stack.Patch.Misc( "Max Health", 200 ); break;
						case 2015: supply.Limit = stack.Patch.Misc( "Max Armor", 200 ); break;
						case 83: supply.Amount = stack.Patch.Misc( "Megasphere Health", 200 ); break;
					}
					if ( type.Id == 2022 && stack.InvulnerabilityMap is not null ) supply.GradingPath = Host.Url( InvulnerabilityTexture.AssetPath( stack.Primary.Name ), "vtex" );
					if ( type.Id == 2023 ) supply.FistPrefab = Host.ThingPrefab( stack, StarterWeapon.Fist );
					supply.PickupSound = LoadSound( type.Category == ThingCategory.Powerup || type.Id is 2013 or 83 ? "DSGETPOW" : "DSITEMUP" );
					break;

				case ThingCategory.Monster when MonsterDefinition.Find( type.Id ) is { } definition:
					title = AddMonster( go, scale, definition ).DisplayName;
					break;

				case ThingCategory.Monster when type.Id == 88:
					var brain = go.AddComponent<BossBrain>();
					brain.Health = type.Health;
					brain.ExplosionPath = Host.ThingPrefab( stack, BrainExplosion.Type.Id );
					brain.UnitScale = scale;
					brain.PainSound = LoadSound( "DSBOSPN" );
					brain.DeathSound = LoadSound( "DSBOSDTH" );
					break;

				case ThingCategory.Monster when type.Id == 72:
					var keen = go.AddComponent<CommanderKeen>();
					keen.Health = type.Health;
					keen.DeathSound = LoadSound( "DSKEENDT" );
					keen.PainSound = LoadSound( "DSKEENPN" );
					break;

				case ThingCategory.Decoration when type is AmbientSound.Definition emitter:
					var ambient = go.AddComponent<AmbientSound>();
					ambient.Clip = LoadSound( emitter.Sound );
					ambient.Repeat = emitter.Repeat;
					ambient.Global = emitter.Global;
					ambient.Interval = emitter.Duration / 35f;
					ambient.UnitScale = scale;
					break;

				case ThingCategory.Light when type == BreakableLamp.Type:
					go.NetworkMode = NetworkMode.Object;
					var lamp = go.AddComponent<BreakableLamp>();
					lamp.Health = type.Health;
					lamp.BreakSound = LoadSound( "DSBREAK" );
					break;

				case ThingCategory.Key:
					var key = go.AddComponent<KeyPickup>();
					key.Item = type.Key;
					key.PickupSound = LoadSound( "DSITEMUP" );
					break;

				case ThingCategory.PlayerStart:
					{
						var spawn = go.AddComponent<SpawnPoint>();
						spawn.Priority = 4 - (type.Id - 1);
						break;
					}

				case ThingCategory.DeathmatchStart:
					{
						var spawn = go.AddComponent<SpawnPoint>();
						go.Tags.Add( "deathmatch" );
						break;
					}

				case ThingCategory.TeleportDestination:
					go.AddComponent<TeleportDestination>();
					break;

			}

			bool touchPickup = type.Category == ThingCategory.Ammo || Weapon.IsPickup( type.Id );
			if ( touchPickup || type.Category is ThingCategory.Key or ThingCategory.Health or ThingCategory.Armor || SupplyPickup.HandlesPowerup( type.Id ) )
			{
				go.NetworkMode = NetworkMode.Object;
				if ( touchPickup ) go.AddComponent<TouchPickup>();
				AddBox( go, scale ).IsTrigger = true;
			}

			if ( type.Flags.HasFlag( ThingTypeFlags.Rigidbody ) )
			{
				var rigidbody = go.AddComponent<Rigidbody>();
				rigidbody.Locking = new PhysicsLock()
				{
					Pitch = true,
					Yaw = true,
					Roll = true
				};
				rigidbody.MassOverride = 30f;
			}

			if ( type.Flags.HasFlag( ThingTypeFlags.Solid ) )
				AddBox( go, scale ).Static = !go.Components.TryGet<Rigidbody>( out _ );

			if ( sprite is not null && frames is { Length: > 0 } && bounds?.Value is { } c )
			{
				var first = frames[0];
				bool bright = (type.Flags & ThingTypeFlags.Bright) != 0;

				// The renderer fits the texture into Size keeping its aspect ratio, so a square of the
				// canvas's longest side gives one texel per map unit. Every frame shares the canvas, so
				// they all line up on the origin.
				var renderer = go.AddComponent<SpriteRenderer>();
				renderer.Sprite = sprite;
				if ( sprite.Animations.Count >= 8 )
				{
					renderer.PlaybackSpeed = 0;
					go.AddComponent<DirectionalSprite>().Renderer = renderer;
				}
				// Starter weapons only have HUD art. Fit it to the pickup height in world space.
				var spriteScale = type.Id is StarterWeapon.Fist or StarterWeapon.Pistol ? type.Height * scale / c.Height : scale;
				renderer.Size = new Vector2( Math.Max( c.Width, c.Height ) ) * spriteScale;
				if ( go.GetComponent<Weapon>() is { } weapon )
				{
					var pivot = c.Origin( type );
					weapon.HeldSpriteOffset = new Vector2( (0.5f - pivot.x) * c.Width, (pivot.y - 0.5f) * c.Height ) * spriteScale;
				}
				renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
				renderer.Billboard = SpriteRenderer.BillboardMode.YOnly;
				renderer.Opaque = type.Id != 58;
				renderer.IsSorted = true;
				renderer.Shadows = type.Category is not (ThingCategory.Projectile or ThingCategory.Effect) && type.Id != 58;

				// Full bright frames ignore sector light; maps tint the rest by their sector's light.
				renderer.Lighting = !bright && type.Id != 58;

				AddThumbnailCamera( go, first, c, spriteScale );
			}

			builder.WithMetadata( "Title", title );

			if ( (type.Flags & ThingTypeFlags.Explosive) != 0 )
			{
				var barrel = go.AddComponent<ExplosiveBarrel>();
				barrel.Health = type.Health;
				barrel.Radius = 128f * scale;
				barrel.ExplodeSound = LoadSound( "DSBAREXP" );
			}
		}

		return _prefab = builder.Create()
			?? throw new InvalidOperationException( $"{Path}: could not create the thing prefab." );
	}

	private BoxCollider AddBox( GameObject go, float scale )
	{
		var box = go.AddComponent<BoxCollider>();
		box.Scale = new Vector3( type.Radius * 2, type.Radius * 2, type.Height ) * scale;
		box.Center = Vector3.Up * (box.Scale.z / 2);
		return box;
	}

	private SoundEvent LoadSound( string lump )
	{
		if ( stack.FindSound( lump, out var owner ) is null ) return null;
		return GameResource.Load<SoundEvent>( Host.Url( GameMount.SoundEventPath( owner.Name, lump ) ) );
	}

	/// <summary>
	/// Frames the thumbnail on the first frame's picture, front on: fitting the prefab's bounds would take in its
	/// colliders (a pickup's trigger, a monster's hull) and leave the sprite small.
	/// </summary>
	private void AddThumbnailCamera( GameObject go, SpriteFrame frame, SpriteCanvas canvas, float scale )
	{
		const float FieldOfView = 15f;
		const float Padding = 0.1f;

		// The picture's middle, from the origin: x right and y down in pixels, as the canvas places it
		var width = frame.Patch.Width;
		var height = frame.Patch.Height;
		var pivot = canvas.Origin( type ) * new Vector2( canvas.Width, canvas.Height );
		float left = frame.Left - canvas.MinX - pivot.x;
		float top = -frame.Patch.TopOffset - canvas.MinY - pivot.y;

		var rotation = Rotation.FromYaw( 180 );
		var centre = rotation.Right * (left + width * 0.5f) * scale - Vector3.Up * (top + height * 0.5f) * scale;
		float extent = MathF.Max( width, height ) * 0.5f * scale * (1f + Padding);
		float distance = extent / MathF.Tan( FieldOfView * 0.5f * MathF.PI / 180f );

		// Not EditorOnly: that's stripped when the prefab loads into its cache scene, which isn't an editor scene
		var thumbnail = new GameObject( go, true, "Thumbnail" )
		{
			LocalRotation = rotation,
			LocalPosition = centre - rotation.Forward * distance
		};
		thumbnail.AddComponent<ThumbnailCamera>().FieldOfView = FieldOfView;
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
