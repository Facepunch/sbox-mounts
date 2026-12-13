using Sandbox.Npcs;

namespace Doom;

public abstract class Weapon : BaseCombatWeapon
{
	internal static bool IsPickup( int id ) => id is StarterWeapon.Pistol or 2001 or 82 or 2002 or 2003 or 2004 or 2005 or 2006;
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

	protected override bool OnDrop()
	{
		var owner = Owner;
		var eye = owner.IsValid() ? owner.EyeTransform : WorldTransform;
		if ( !base.OnDrop() ) return false;

		WorldPosition = eye.Position + Vector3.Down * 12f;
		WorldRotation = Rotation.FromYaw( eye.Rotation.Yaw() );
		if ( GetComponent<Rigidbody>( true ) is not { } body )
		{
			// Map pickups stay fixed until dropped. Keep the pickup trigger separate from the floor contact.
			var box = AddComponent<BoxCollider>();
			box.Scale = new Vector3( 12, 12, 4 );
			box.Center = Vector3.Up * 2;
			body = AddComponent<Rigidbody>();
			if ( Network.Active ) GameObject.Network.Refresh();
		}
		body.AngularVelocity = Vector3.Zero;
		body.Velocity = eye.Forward * 400f;
		return true;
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

	public sealed override void DrawHud( Painter painter, Vector2 center )
	{
		base.DrawHud( painter, center );
		if ( Owner is { ThirdPerson: false } ) DrawFirstPerson( painter, center );
	}

	protected abstract void DrawFirstPerson( Painter painter, Vector2 center );

	[Property] public Texture CrosshairTexture { get; set; }
	[ConVar( "doom.crosshair", ConVarFlags.Saved )] private static bool ShowCrosshair { get; set; } = true;

	private Color SpriteTint => Owner.IsValid() && Owner.GetComponent<PartialInvisibility>() is { DrawFuzz: true }
		? PartialInvisibility.FuzzTint( Color.White ) : Color.White;

	private Vector2 bob;

	protected void UpdateReadyBob( int attackTic, int readyTic )
	{
		if ( attackTic >= 0 && attackTic < readyTic ) return;
		var momentum = Owner.Velocity.WithZ( 0 ) / (35 * GameMount.WorldUnitsPerMapUnit);
		var amplitude = System.MathF.Min( momentum.LengthSquared * 0.25f, 16 );
		var phase = Time.Now * (35 * System.MathF.Tau / 64);
		bob = new Vector2( 1 + amplitude * System.MathF.Cos( phase ), amplitude * System.MathF.Abs( System.MathF.Sin( phase ) ) );
	}

	protected void DrawFrame( Painter painter, Vector2 center, int index )
	{
		if ( Frames is null || (uint)index >= (uint)Frames.Length ) return;
		var frame = Frames[index];
		if ( string.IsNullOrEmpty( frame.Path ) ) return;
		if ( textures?.Length != Frames.Length ) textures = new Texture[Frames.Length];
		var texture = textures[index] ??= Texture.Load( frame.Path, false );
		if ( texture is not { IsError: false } ) return;
		var scale = new Vector2( center.y / 120f, center.y / 100f );
		var origin = new Vector2( center.x, center.y * 2 ) + (bob - new Vector2( 160, 168 ) - frame.Origin) * scale;
		painter.Texture( texture, new Rect( origin, new Vector2( texture.Width, texture.Height ) * scale ), SpriteTint, Sandbox.Rendering.FilterMode.Point );
	}

	/// <summary>From the pickup sprite's origin to its middle, in world units (right, up). Centres the held sprite on the hand.</summary>
	[Property] public Vector2 HeldSpriteOffset { get; set; }

	/// <summary>Pickups are drawn life size on the floor, which is far too big in a player's hand.</summary>
	private const float HeldSpriteScale = 0.4f;

	/// <summary>Without a world model prefab, third person shows the pickup sprite in the holder's hand, muzzle forward.</summary>
	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( WorldModel.IsValid() || Application.IsHeadless ) return;
		if ( GetComponent<SpriteRenderer>( true ) is not { Sprite: not null } pickup || HolderRenderer is not { IsValid: true } body ) return;

		var hand = body.GetBoneObject( HoldBone ) ?? body.GameObject;
		var go = new GameObject( hand, true, "Held Sprite" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var renderer = go.AddComponent<SpriteRenderer>();
		renderer.Sprite = pickup.Sprite;
		renderer.Size = pickup.Size * HeldSpriteScale;
		renderer.TextureFilter = pickup.TextureFilter;
		renderer.Opaque = pickup.Opaque;
		renderer.IsSorted = pickup.IsSorted;
		renderer.Lighting = pickup.Lighting;
		renderer.Shadows = pickup.Shadows;
		renderer.Billboard = SpriteRenderer.BillboardMode.None;
		// The texture's right (the muzzle) is the sprite's local +Y and its up is +Z; line them up with the
		// hand's forward and up. Unbillboarded sprites mirror their pivot, so from the object's origin the
		// middle sits the opposite way to HeldSpriteOffset: move the origin by it to centre the gun on the hand.
		var offset = HeldSpriteOffset * HeldSpriteScale;
		go.LocalRotation = Rotation.FromYaw( -90 );
		go.LocalPosition = Vector3.Forward * offset.x + Vector3.Up * offset.y;
		WorldModel = go;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( GetComponent<SpriteRenderer>( true ) is { } pickup && pickup.Enabled == IsHeld )
			pickup.Enabled = !IsHeld;
		if ( WorldModel.IsValid() && WorldModel.GetComponent<SpriteRenderer>() is { } held )
			held.Color = SpriteTint;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !ShowCrosshair ) return;
		using var scope = painter.Scope();
		painter.BlendMode = BlendMode.Normal;
		if ( CrosshairTexture is { IsError: false } texture )
		{
			var size = new Vector2( texture.Width, texture.Height ) * (2 * painter.Bounds.Height / 1080f);
			painter.Texture( texture, new Rect( center - size / 2, size ), new Color( 0, 1, 0 ) );
			return;
		}
		painter.Fill = !HasPrimaryAmmo() || IsReloading || NextPrimaryFire > 0 ? CrosshairNoShoot : CrosshairCanShoot;
		painter.Stroke = Stroke.Solid( Color.Black, 1f ).WithAlignment( Stroke.StrokeAlignment.Outside );
		painter.Circle( center, 1.5f );
	}
}
