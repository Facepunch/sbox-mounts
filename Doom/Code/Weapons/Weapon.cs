using Sandbox.Npcs;

namespace Doom;

public abstract class Weapon : BaseCombatWeapon
{
	internal static bool IsPickup( int id ) => id is 2001 or 82 or 2002 or 2003 or 2004 or 2005 or 2006;
	[Property] public int ThingId { get; set; }
	[Property] public SoundEvent PickupSound { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int PickupAmmo { get; set; }

	private bool AlreadyOwned( BaseInventoryComponent inventory ) =>
		inventory.Items.OfType<Weapon>().Any( gun => gun != this && gun.ThingId == ThingId && gun.GetType() == GetType() && !gun.GameObject.IsDestroyed );

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		!AlreadyOwned( inventory ) || (PickupAmmo > 0 && PrimaryAmmoType is not null
		&& inventory.GetAmmo( PrimaryAmmoType ) < AmmoPickup.Capacity( inventory, PrimaryAmmoType ));

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !AlreadyOwned( inventory ) ) return true;
		if ( Inventory is null && AmmoPickup.Give( inventory, PrimaryAmmoType, PickupAmmo ) )
		{
			PlayPickupSound( inventory );
			GameObject.Destroy();
		}
		return false;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		AmmoPickup.Give( inventory, PrimaryAmmoType, PickupAmmo );
		PickupAmmo = 0;
		PlayPickupSound( inventory );
	}

	private void PlayPickupSound( BaseInventoryComponent inventory )
	{
		if ( inventory.GetComponentInParent<PlayerController>() is { IsValid: true } player )
			MapAudio.Play( PickupSound, player.WorldPosition, player );
	}

	public readonly record struct Frame( string Path, Vector2 Origin );
	[Property] public Frame[] Frames { get; set; } = [];
	private Texture[] textures;

	public override bool CanSecondaryAttack() => false;

	private TimeUntil nextNoise;

	protected void AlertMonsters()
	{
		if ( !Networking.IsHost || nextNoise > 0 || !Owner.IsValid() ) return;
		nextNoise = 0.25f;
		Scene.GetSystem<NpcSystem>()?.EmitStimulus( StimulusKinds.Gunshot, Owner.WorldPosition, Owner.GameObject, radius: 3000, lifetime: 1.5f );
	}

	[Property] public SoundEvent FireSound { get; set; }

	protected SoundHandle PlayWeaponSound( SoundEvent sound )
	{
		if ( Application.IsHeadless || sound is null ) return null;
		return Owner is { IsValid: true, IsProxy: false } ? MapAudio.PlayAtListener( sound ) : GameObject.PlaySound( sound );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents ) return;
		PlayWeaponSound( FireSound );
		AlertMonsters();
	}

	protected override void OnParentChanged( GameObject oldParent, GameObject newParent )
	{
		base.OnParentChanged( oldParent, newParent );
		if ( GetComponent<SpriteRenderer>( true ) is { } pickup )
			pickup.Enabled = !IsHeld;
	}

	protected void FireHitscan( float yawSpread, bool verticalSpread = false )
	{
		var aim = AimRay;
		var shots = new ShotEffect[Ballistics.Pellets];
		for ( int i = 0; i < shots.Length; i++ )
		{
			float yaw = yawSpread == 0 ? 0 : Scatter() * yawSpread;
			var direction = Rotation.FromYaw( yaw ) * aim.Forward;
			if ( verticalSpread ) direction = (direction + Vector3.Up * (Scatter() / 2048f)).Normal;
			var ray = new Ray( aim.Position, direction );
			var hit = BulletTrace( ray, Ballistics.Range, 0 ).Run();
			ShootBullet( hit, 5 * Game.Random.Int( 1, 3 ), Ballistics.Force );
			shots[i] = new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, NoEvents: i > 0 );
		}
		ShootEffects( shots );
	}

	private static int Scatter() => Game.Random.Int( 0, 255 ) - Game.Random.Int( 0, 255 );

	protected void DrawFrame( Painter painter, Vector2 center, int index )
	{
		var frame = Frames[index];
		if ( string.IsNullOrEmpty( frame.Path ) ) return;
		textures ??= new Texture[Frames.Length];
		var texture = textures[index] ??= Texture.Load( frame.Path, false );
		if ( texture is not { IsError: false } ) return;
		var scale = new Vector2( center.y / 120f, center.y / 100f );
		var origin = new Vector2( center.x, center.y * 2 ) - (new Vector2( 160, 168 ) + frame.Origin) * scale;
		var tint = Owner.IsValid() && Owner.GetComponent<PartialInvisibility>() is { DrawFuzz: true }
			? Color.Black.WithAlpha( 0.35f ) : Color.White;
		painter.Texture( texture, new Rect( origin, new Vector2( texture.Width, texture.Height ) * scale ), tint, Sandbox.Rendering.FilterMode.Point );
	}
}
