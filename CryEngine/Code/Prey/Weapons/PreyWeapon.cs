using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Npcs;
using Prey.Audio;

namespace Prey;

/// <summary>
/// One of the game's weapons, that players and people carry. Whoever holds it sees Morgan's own arms with it, moving as they
/// do in the game; everyone else sees it in their hand. What each kind does is up to those that build on this.
/// </summary>
public abstract class PreyWeapon : BaseCombatWeapon
{
	/// <summary>Which one it is, such as "shotgun".</summary>
	[Property] public string KindId { get; set; }

	/// <summary>How it looks lying around, which it doesn't while it's held.</summary>
	[Property] public ModelRenderer Pickup { get; set; }

	WeaponKind kind;
	internal WeaponKind Kind => kind ??= WeaponKind.Get( KindId );

	private protected ViewAssets Assets { get; private set; }
	private protected ViewAnimator Hands { get; private set; }
	private protected SoundSource Sounds { get; private set; }
	private protected Dictionary<string, float> Lengths { get; private set; } = new();
	SkinnedModelRenderer arms;

	/// <summary>How wide the game shows it, in degrees, whatever the player has set for the rest.</summary>
	const float ViewWidth = 80;

	private protected float LengthOf( string move, float otherwise = 0.5f ) => Lengths.GetValueOrDefault( move, otherwise );

	/// <summary>Somebody who plays has it, on this machine.</summary>
	private protected bool Mine => !IsProxy && IsHeld && Holder is PlayerController;

	protected override void OnStart()
	{
		base.OnStart();
		_ = Load();
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is not { } host || Kind is null )
			return;
		try
		{
			var its = Kind;
			Lengths = await GameTask.RunInThreadAsync( () => host.GetLengths( its ) );
			if ( Application.IsHeadless )
				return;
			await GameTask.MainThread();
			if ( await host.GetSounds() is { } shelf && IsValid )
				Sounds = new SoundSource( shelf );
			// People have no use for how it looks to them
			if ( IsValid && Holder is not BaseNpc )
				await LoadView( host );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: couldn't load the {Kind.Title}: {e.Message}" );
		}
	}

	bool viewing;

	async Task LoadView( PreyGameMount host )
	{
		if ( viewing || Application.IsHeadless )
			return;
		viewing = true;
		var assets = await host.GetView( Kind );
		if ( !IsValid )
			return;
		Assets = assets;
		if ( IsActive )
			CreateViewModel();
	}

	// ---- How it's seen

	/// <summary>How it lies in the hand of one of s&amp;box's people.</summary>
	private protected virtual Transform InHand => new( Vector3.Zero, Rotation.Identity );

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( !Pickup.IsValid() || Pickup.Model is null || HolderRenderer is not { } body || !body.IsValid() )
			return;
		var hand = body.GetBoneObject( HoldBone );
		WorldModel = new GameObject( hand ?? GameObject, true, "World Model" );
		WorldModel.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var shown = new GameObject( WorldModel, true, "Model" );
		if ( hand.IsValid() )
			shown.LocalTransform = InHand;
		shown.AddComponent<ModelRenderer>().Model = Pickup.Model;
		if ( Kind.Both && body.GetBoneObject( HoldBone.Replace( "_r", "_l" ) ) is { } other && other.IsValid() )
		{
			second = new GameObject( other, true, "World Model" );
			second.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			second.LocalTransform = InHand;
			second.AddComponent<ModelRenderer>().Model = Pickup.Model;
			second.Tags.Add( "thirdperson" );
		}
		var view = WorldModel.AddComponent<BaseWeaponModel>();
		view.MuzzleEffect = view.EjectBrass = view.TracerEffect = null;
		view.MuzzleGameObject = new GameObject( shown, true, "muzzle" ) { LocalPosition = Space.Point( Kind.Muzzle ) };
	}

	GameObject second;

	protected override void DestroyWorldModel()
	{
		base.DestroyWorldModel();
		second?.Destroy();
		second = null;
	}

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || Assets is not { Model: { } model } || !Mine )
			return;
		// It turns about the eyes, as every other game's does, since other mods lean such a thing a little
		var go = new GameObject( GameObject, false, "View Model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		arms = new GameObject( go, true, "Arms" ) { LocalPosition = -Assets.Eye }.AddComponent<SkinnedModelRenderer>();
		arms.RenderType = ModelRenderer.ShadowRenderType.Off;
		arms.Model = model;
		arms.UseAnimGraph = true;
		arms.Animation.Graph = Assets.Graph;
		if ( Kind.InOwnHands )
		{
			// Named and joined as s&box's own weapons have them, so that whoever dresses those dresses these
			var own = new GameObject( go, true, "Hands" ).AddComponent<SkinnedModelRenderer>();
			own.RenderType = ModelRenderer.ShadowRenderType.Off;
			own.UseAnimGraph = false;
			own.Model = Model.Load( OwnHands.Arms );
			own.BoneMergeTarget = arms;
		}
		var view = go.AddComponent<BaseWeaponModel>();
		view.MuzzleEffect = view.EjectBrass = view.TracerEffect = null;
		muzzle = new GameObject( go, true, "muzzle" );
		// What it's in is stretched, and it isn't to be
		muzzle.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		view.MuzzleGameObject = muzzle;
		ViewModel = go;
		go.Enabled = true;
		Hands = new ViewAnimator( Assets, arms );
		Hands.Play( "select", 0 );
		looked = null;
		lag = 0;
	}

	GameObject muzzle;

	protected override void DestroyViewModel()
	{
		base.DestroyViewModel();
		Hands = null;
		arms = null;
		muzzle = null;
	}

	Angles? looked;
	Vector2 lag;

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( !ViewModel.IsValid() || Assets is null )
			return;
		// It's a little behind as one looks around
		var now = view.Rotation.Angles();
		if ( looked is { } before )
			lag += new Vector2( MathX.DeltaDegrees( now.yaw, before.yaw ), MathX.DeltaDegrees( now.pitch, before.pitch ) );
		looked = now;
		lag = lag.Clamp( -10, 10 ) * MathF.Exp( -Time.Delta * 14 );
		var rotation = view.Rotation * Rotation.From( lag.y * 0.35f, lag.x * 0.35f, 0 );

		float depth = 1;
		if ( !camera.Orthographic )
		{
			float wanted = MathF.Tan( ViewWidth.DegreeToRadian() * 0.5f );
			if ( camera.FovAxis == CameraComponent.Axis.Vertical )
				wanted *= 9f / 16f;
			else if ( camera.ScreenRect is { Width: > 0, Height: > 0 } screen )
				wanted *= 9f / 16f * screen.Width / screen.Height;
			depth = wanted / MathF.Tan( Math.Clamp( view.FieldOfView, 1, 179 ).DegreeToRadian() * 0.5f );
		}
		// Drawn narrower than what's around by having it reach further
		ViewModel.WorldTransform = new Transform( view.Position, rotation, new Vector3( depth, 1, 1 ) );
		if ( muzzle.IsValid() && arms.TryGetBoneTransform( Assets.Muzzle.Bone, out var bone ) )
		{
			// What it's stretched by goes along the view, and not along that bone
			var all = arms.WorldTransform;
			var (back, whole) = (all.Rotation.Inverse, all.Scale);
			var on = new Transform( back * (bone.Position - all.Position) / whole, back * bone.Rotation ).ToWorld( Assets.Muzzle.At );
			muzzle.WorldTransform = new Transform( all.Position + all.Rotation * (on.Position * whole), all.Rotation * on.Rotation );
		}
		OnPlaced();
	}

	/// <summary>It's where it's going to be seen in this frame.</summary>
	private protected virtual void OnPlaced() { }

	/// <summary>Its muzzle, as whoever looks sees it.</summary>
	private protected Transform MuzzleSeen => Mine && muzzle.IsValid() && Owner is { ThirdPerson: false } ? muzzle.WorldTransform : WorldModel.IsValid() && WorldModel.GetComponent<BaseWeaponModel>() is { } model ? model.GetMuzzleTransform() : new Transform( AimRay.Position, Rotation.LookAt( AimRay.Forward ) );

	// ---- What's done with it

	readonly List<(float At, string Sound)> due = new();

	/// <summary>Has it be seen and heard being used, on this machine.</summary>
	private protected void Show( string move, float blend = 0.08f, float rate = 1, bool hold = false, bool loop = false )
	{
		if ( Kind.Find( move ) is not { } its )
			return;
		Hands?.Play( move, blend, rate, hold, loop );
		// What was still to come of the last one won't
		due.RemoveAll( x => x.Sound is not null && x.At > Time.Now + 0.1f );
		Hear( its, 0, rate );
	}

	private protected void ShowThen( string move, float after, bool loop = false )
	{
		if ( Kind.Find( move ) is not { } its )
			return;
		Hands?.Then( move, loop );
		Hear( its, after, 1 );
	}

	void Hear( HandMove move, float after, float rate )
	{
		foreach ( var (at, sound) in move.Sounds )
		{
			if ( after + at <= 0 )
				Hear( sound );
			else
				due.Add( (Time.Now + after + at / rate, sound) );
		}
	}

	private protected void Hear( string sound ) => Sounds?.Play( sound );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Pickup.IsValid() && Pickup.Enabled == IsHeld )
			Pickup.Enabled = !IsHeld;
		for ( int i = due.Count - 1; i >= 0; i-- )
		{
			if ( due[i].At > Time.Now )
				continue;
			var (_, sound) = due[i];
			due.RemoveAt( i );
			if ( IsHeld )
				Hear( sound );
		}
		if ( Sounds is not null )
		{
			Sounds.Position = MuzzleSeen.Position;
			Sounds.Update();
		}
		if ( Hands is not null && arms.IsValid() && Holder is PlayerController player )
			Hands.Update( Time.Delta, player.Velocity.WithZ( 0 ).Length / Space.Metre, player.IsOnGround );
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		due.Clear();
		Sounds?.Stop();
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		due.Clear();
		if ( Holder is not PlayerController )
			return;
		due.Add( (Time.Now, Kind?.Equip) );
		// One that somebody has dropped hasn't been looked at that way yet
		if ( Assets is null && Kind is not null && PreyGameMount.Current is { } host )
			_ = LoadView( host );
	}

	protected override void OnHolstered()
	{
		base.OnHolstered();
		Sounds?.Stop( 0.1f );
	}

	/// <summary>The game's own effect at the muzzle.</summary>
	private protected EffectPlayer Flash( string effect, float lasts = 1.5f, float size = 1 )
	{
		if ( effect is null || Application.IsHeadless )
			return null;
		var at = MuzzleSeen;
		var follows = Mine && muzzle.IsValid() && Owner is { ThirdPerson: false } ? muzzle : WorldModel.IsValid() ? WorldModel.GetComponent<BaseWeaponModel>()?.MuzzleGameObject : null;
		return EffectPlayer.At( Scene, new Transform( at.Position, follows.IsValid() ? Rotation.Identity : at.Rotation ), follows.IsValid() ? follows : null, lasts, size, effect );
	}

	public override void DryFire()
	{
		if ( Kind.DryFire is { } click )
			Hear( click );
		base.DryFire();
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( !Kind.OneByOne )
		{
			Show( "reload" );
			if ( Kind.Find( "reload_out" ) is not null )
				ShowThen( "reload_out", LengthOf( "reload" ) );
			return;
		}
		Show( "reload_in" );
		ShowThen( "reload", LengthOf( "reload_in" ) );
	}

	protected override void OnReloadInserted()
	{
		base.OnReloadInserted();
		if ( Kind.OneByOne && Clip1 < ClipMaxSize )
			ShowThen( "reload", 0.05f );
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		if ( Kind.OneByOne )
			ShowThen( "reload_out", 0.1f );
	}

	protected override void OnReloadCancelled()
	{
		base.OnReloadCancelled();
		due.Clear();
		Hands?.End( 0.1f );
	}

	// ---- Whom it hits

	/// <summary>What's within reach, and what leaves the hand, starts at the eyes, however far behind them the camera is.</summary>
	private protected Ray HandRay
	{
		get
		{
			var ray = AimRay;
			if ( Holder is not PlayerController { ThirdPerson: true } player )
				return ray;
			var eyes = player.EyePosition;
			ray.Position += ray.Forward * MathF.Max( Vector3.Dot( eyes - ray.Position, ray.Forward ), 0 );
			var to = BulletTrace( ray, 5000, 0 ).Run().EndPosition - eyes;
			return new Ray( eyes, to.Length > 20 ? to.Normal : ray.Forward );
		}
	}

	/// <summary>What it does to someone this far off, in units.</summary>
	private protected float Fade( float distance ) => Kind.Fades <= 0 ? 1 : MathF.Max( 1 - MathF.Max( distance / Space.Metre - Kind.Reach, 0 ) * Kind.Fades, 0.2f );

	/// <summary>Whether what was hit is the head of somebody.</summary>
	private protected static bool IsHead( SceneTraceResult hit )
	{
		if ( !hit.Hit || !hit.GameObject.IsValid() || hit.GameObject.GetComponentInParent<Person>() is not { Health: > 0 } person || !person.Renderer.IsValid() || !person.Renderer.TryGetBoneTransform( "head_jnt", out var head ) )
			return false;
		float along = MathF.Max( Vector3.Dot( head.Position + Vector3.Up * 3 - hit.StartPosition, hit.Direction ), 0 );
		return (hit.StartPosition + hit.Direction * along).Distance( head.Position + Vector3.Up * 3 ) < 6.5f;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( Owner is { ThirdPerson: false } && !IsReloading )
			Sight( painter, center );
	}

	/// <summary>The game's is a plain dot, with marks to either side for what spreads.</summary>
	private protected virtual void Sight( Painter painter, Vector2 center )
	{
		using var scope = painter.Scope();
		painter.Fill = HasPrimaryAmmo() ? Color.White.WithAlpha( 0.9f ) : new Color( 1, 0.3f, 0.25f, 0.9f );
		painter.Stroke = Stroke.Solid( Color.Black.WithAlpha( 0.5f ), 1 ).WithAlignment( Stroke.StrokeAlignment.Outside );
		painter.Circle( center, 1.8f );
	}
}

/// <summary>A pistol or a shotgun of the game's.</summary>
[Title( "Prey Gun" ), Category( "Prey" ), Icon( "gps_fixed" ), Hide]
public sealed class PreyGun : PreyWeapon
{
	private protected override Transform InHand => Kind.Hold == WeaponHolds.Pistol ? new( new Vector3( 0, 0, 0 ) ) : base.InHand;

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() )
			return;
		var aim = AimRay;
		var spread = CurrentSpread;
		var volley = new ShotEffect[Math.Max( Kind.Pellets, 1 )];
		for ( int i = 0; i < volley.Length; i++ )
		{
			var ray = aim;
			ray.Forward = aim.Forward.WithAimCone( spread.x, spread.y );
			var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).Run();
			float damage = Ballistics.Damage * Fade( hit.Distance );
			var tags = new TagSet { "bullet" };
			if ( IsHead( hit ) )
			{
				tags.Add( "head" );
				damage *= 2.5f;
			}
			ShootBullet( hit, damage, Ballistics.Force, tags );
			volley[i] = new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, null, i > 0 );
		}
		TimeSinceShoot = 0;
		ShootEffects( volley );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents || Application.IsDedicatedServer )
			return;
		Show( "fire", 0.03f );
		Flash( Kind.Flash );
		if ( Kind.Shell is { } shell )
		{
			var at = MuzzleSeen;
			at.Position = at.PointToWorld( Space.Point( Kind.Port ) - Space.Point( Kind.Muzzle ) );
			EffectPlayer.At( Scene, new Transform( at.Position, at.Rotation * Rotation.FromYaw( -90 ) ), null, 3, 1, shell );
		}
	}

	private protected override void Sight( Painter painter, Vector2 center )
	{
		base.Sight( painter, center );
		if ( Kind.Pellets < 2 || !Scene.Camera.IsValid() )
			return;
		using var scope = painter.Scope();
		painter.Fill = Color.Transparent;
		painter.Stroke = Stroke.Solid( Color.White.WithAlpha( 0.55f ), 1.5f );
		float width = Scene.Camera.ScreenRect.Height * MathF.Tan( CurrentSpread.x.DegreeToRadian() * 0.5f ) / MathF.Tan( Scene.Camera.FieldOfView.DegreeToRadian() * 0.5f );
		painter.Circle( center, Math.Clamp( width, 12, 160 ) );
	}
}
