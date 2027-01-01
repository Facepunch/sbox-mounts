using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs;
using System;
using System.Linq;
using static BlakeStone.Floor;

namespace BlakeStone;

internal sealed class GunPrefab( int rank ) : ResourceLoader<BlakeStoneMount>
{
	PrefabFile prefab;
	protected override object Load()
	{
		if ( IsShutdown ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			string name = rank switch
			{
				0 => "Auto-Charge Pistol",
				1 => "Pistol",
				2 => "Auto-Burst Rifle",
				3 => "Particle Charged ION Cannon",
				_ => "Grenade Launcher"
			};
			var obj = new GameObject( true, "Blake Stone " + name );
			var gun = obj.AddComponent<BlakeGun>();
			gun.Rank = gun.PreferredSlot = rank;
			gun.DisplayName = name;
			gun.HoldType = rank < 2 ? "pistol" : "rifle";
			gun.UsesAmmo = gun.UsesClips = false;
			gun.PrimaryAutomatic = rank >= 2;
			gun.UsableByNpcs = true;
			gun.PrimaryDelay = (rank switch { 0 => 50, 1 => 24, 2 => 11, 3 => 9, _ => 12 }) / 70f;
			int burst = rank switch { 0 or 1 => 1, 3 => 48, _ => 32 };
			float rest = rank < 2 ? gun.PrimaryDelay : 0;
			gun.Npc = new BaseCombatWeapon.NpcUsage
			{
				CanBePickedUp = true,
				BurstMin = burst,
				BurstMax = burst,
				RestMin = rest,
				RestMax = rest,
				SpreadScale = 0
			};
			gun.DisplayIcon = Texture.Load( $"mount://bstone/sprites/{670 + rank * 5:D3}.vtex", false );
			var model = Model.Load( $"mount://{Host.Ident}/held/{(rank == 1 ? 5 : rank)}.vmdl" );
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
			builder.WithMetadata( "Title", name );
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

public sealed class BlakeGun : BaseCombatWeapon
{
	[Property] public int Rank { get; set; }
	[Sync( SyncFlags.FromHost )] public int Frame { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Charge { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Lives { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Points { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Ready { get; private set; }
	Attack clock;
	double npcReady;
	BlakeWorld world;
	bool last, down, pressed;
	float halfCone = 9;
	Texture picture;
	int drawn = -1;

	internal Vector3 RenderedMuzzle( Vector3 fallback ) => WorldModel.IsValid() && WorldModel.Active ? Muzzle( true ) : fallback;

	internal Vector3 Muzzle( bool rendered )
	{
		var p = HandArt.Profile( Rank );
		var tip = HandModel.Point( Rank, p.MuzzleX, p.MuzzleY, 0 );
		if ( rendered && WorldModel.IsValid() && WorldModel.Active ) return WorldModel.WorldTransform.PointToWorld( tip );
		var hand = HolderRenderer.IsValid() ? HolderRenderer.GetBoneObject( HoldBone ) : null;
		if ( !hand.IsValid() && Holder is BaseNpc npc ) return npc.EyePosition;
		var pos = hand.IsValid() ? hand.WorldPosition : Owner.EyePosition + Owner.WorldRotation.Forward * 12 - Vector3.Up * 10;
		var rot = hand.IsValid() ? hand.WorldRotation : Owner.WorldRotation;
		return pos + rot * HandModel.InHand( Rank ) * tip;
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( Application.IsHeadless || WorldModel.IsValid() || !HolderRenderer.IsValid() ) return;
		var hand = HolderRenderer.GetBoneObject( HoldBone );
		if ( !hand.IsValid() ) return;
		var obj = new GameObject( hand, true, "Held Blake weapon" );
		obj.LocalRotation = HandModel.InHand( Rank );
		obj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		obj.AddComponent<ModelRenderer>().Model = Model.Load( $"mount://bstone/held/{Rank}.vmdl" );
		WorldModel = obj;
	}
	[Property] public ModelRenderer PickupArt { get; set; }
	protected override void OnStart()
	{
		base.OnStart();
		UpdatePickupArt();
	}
	void UpdatePickupArt()
	{
		if ( PickupArt.IsValid() && PickupArt.Enabled == IsHeld ) PickupArt.Enabled = !IsHeld;
	}

	bool reserveIssued;

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !IsHeld && Networking.IsHost && inventory.GetComponent<PlayerController>() is { } player &&
			Find( inventory, Rank ) is { } owned && owned != this )
		{
			if ( Rank > 0 && !GameObject.IsDestroyed )
			{
				world = BlakeWorld.ForInventory( this );
				var kit = world.Inventory( player.Network.Owner ?? Connection.Local );
				int health = 0, cards = 0;
				int item = Rank switch { 1 => 24, 2 => 27, 3 => 28, _ => 46 };
				int cue = kit.Collect( item, ref health, ref cards, 0 );
				world.PlayCue( 64 + cue, player.WorldPosition );
				GameObject.Destroy();
			}
			return false;
		}
		return base.OnAdding( inventory );
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( !Networking.IsHost ) return;
		world = BlakeWorld.ForInventory( this );
		if ( reserveIssued || inventory.GetComponent<PlayerController>() is not { } player ) return;
		reserveIssued = true;
		if ( world.Granting == inventory || Rank == 0 ) return;
		var kit = world.Inventory( player.Network.Owner ?? Connection.Local );
		kit.Charge = Math.Min( 100, kit.Charge + 8 );
	}

	// Same player drop integration as the mounted Quake weapons.
	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !base.OnDrop() ) return false;
		last = down = pressed = false;
		npcReady = 0;
		if ( Networking.IsHost ) { Charge = Points = Lives = Frame = 0; Ready = 0; }
		if ( player.IsValid() )
		{
			WorldPosition = player.EyePosition;
			WorldRotation = Rotation.FromYaw( player.EyeAngles.yaw );
			Tags.Remove( "nocollide_props" );
			if ( GetComponent<Rigidbody>( true ) is { } body )
				body.Velocity = player.Velocity + player.EyeAngles.Forward * 200 + Vector3.Up * 100;
		}
		UpdatePickupArt();
		return true;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( !Networking.IsHost ) return;
		clock ??= new Attack( Rank );
		clock.Deploy( Time.Now );
		Frame = 0;
	}

	protected override void OnHolstered()
	{
		last = down = pressed = false;
		if ( Networking.IsHost ) Frame = 0;
		base.OnHolstered();
	}

	protected override bool WantsPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack()
	{
		if ( Holder is BaseNpc npc )
		{
			if ( !Networking.IsHost || !IsHeld || Inventory?.ActiveItem != this || npc.Health <= 0 || Time.Now < npcReady ) return;
			npcReady = Time.Now + PrimaryDelay;
			if ( !world.IsValid() ) world = Scene.GetAllComponents<BlakeWorld>().FirstOrDefault();
			var fight = npc.ActiveSchedule as Sandbox.Npcs.Schedules.CombatEngageSchedule;
			if ( world.IsValid() ) world.NpcShot( this, npc, fight?.Target );
			return;
		}
		if ( IsProxy || !Owner.IsValid() || Inventory?.ActiveItem != this ) return;
		last = true;
		if ( Networking.IsHost ) InputEdge( true, Preferences.FieldOfView );
		else Button( true, Preferences.FieldOfView );
	}

	[Rpc.Host]
	void Button( bool value, float fov )
	{
		if ( !Owner.IsValid() || Owner.Network.Owner != Rpc.Caller || Inventory?.ActiveItem != this || !float.IsFinite( fov ) ) return;
		InputEdge( value, fov );
	}

	void InputEdge( bool value, float fov )
	{
		halfCone = Math.Clamp( fov, 1, 120 ) * .1f;
		if ( value && !down ) pressed = true;
		down = value;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdatePickupArt();
		if ( !IsHeld || !Owner.IsValid() || Inventory?.ActiveItem != this ) return;
		if ( !IsProxy && last != Input.Down( "attack1" ) )
		{
			last = !last;
			if ( last ) PrimaryAttack();
			else if ( Networking.IsHost ) InputEdge( false, Preferences.FieldOfView );
			else Button( false, Preferences.FieldOfView );
		}
		if ( !Networking.IsHost || clock == null || Owner.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) return;
		if ( !world.IsValid() ) world = Scene.GetAllComponents<BlakeWorld>().FirstOrDefault();
		var owner = Owner.Network.Owner ?? Connection.Local;
		if ( !world.IsValid() || owner == null ) return;
		var kit = world.Inventory( owner );
		if ( pressed ) clock.Press( Time.Now, kit.Charge );
		pressed = false;
		int previous = clock.Frame;
		bool fire = clock.Advance( Time.Now, down, ref kit.Charge );
		if ( Frame != clock.Frame ) Frame = clock.Frame;
		if ( Charge != kit.Charge ) Charge = kit.Charge;
		if ( Points != kit.LifeScore ) Points = kit.LifeScore;
		if ( Lives != kit.Lives ) Lives = kit.Lives;
		if ( Ready != (float)clock.Ready ) Ready = (float)clock.Ready;
		if ( fire )
		{
			Gesture();
			world.Fire( this, Owner, halfCone );
		}
		else if ( previous == 4 && Frame == 0 && Rank > 0 && kit.Charge == 0 )
		{
			var backup = Find( Inventory, 0 );
			if ( backup.IsValid() ) Inventory.Switch( backup, false );
		}
	}

	internal static BlakeGun Find( BaseInventoryComponent bag, int rank )
	{
		foreach ( var item in bag.Items )
			if ( item is BlakeGun gun && gun.Rank == rank ) return gun;
		return null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Gesture()
	{
		if ( !Application.IsHeadless && HolderRenderer.IsValid() )
			HolderRenderer.Animation.Parameters.TryTrigger( "b_attack" );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center ) { }
	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( !Owner.IsValid() ) return;
		if ( !world.IsValid() ) world = Scene.GetAllComponents<BlakeWorld>().FirstOrDefault();
		float reserved = world.IsValid() ? world.DrawStatus( painter, this ) : 0;
		if ( Owner.ThirdPerson ) return;
		if ( drawn != Frame )
		{
			drawn = Frame;
			picture = Texture.Load( $"mount://bstone/sprites/{668 + Rank * 5 + Frame:D3}.vtex", false );
		}
		float size = MathF.Floor( Screen.Height * .75f );
		painter.Texture( picture, new Rect( (Screen.Width - size) / 2, Screen.Height - size - reserved, size, size ),
			Color.White, Sandbox.Rendering.FilterMode.Point );
	}
}

public sealed partial class BlakeWorld
{
	static int ByteRoll() => Game.Random.Int( 0, 255 );

	internal static int Distance( Vector3 a, Vector3 b ) =>
		Math.Max( Math.Abs( Cell( a.x ) - Cell( b.x ) ), Math.Abs( Cell( a.y ) - Cell( b.y ) ) );

	static int ShotCue( int rank ) => rank switch { 0 => 64 + 23, 1 => 1, 2 => 2, 3 => 0, _ => 46 };

	internal void NpcShot( BlakeGun gun, BaseNpc npc, GameObject target )
	{
		if ( !target.IsValid() || target.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim ) return;
		var actor = victim as BlakeActor;
		if ( gun.Rank < 2 && actor?.Kind == "hangterrot" ) return;
		var aim = actor.IsValid() ? actor.Center : target.GetBounds().Center;
		var origin = gun.Muzzle( false );
		if ( gun.Rank == 4 )
		{
			float yaw = (aim - origin).EulerAngles.yaw + 1 - Game.Random.Int( 0, 3 );
			Launch( npc.GameObject, gun.GameObject, origin, Rotation.FromYaw( yaw ).Forward );
			PlayCue( ShotCue( gun.Rank ), npc.WorldPosition );
			return;
		}
		if ( gun.Rank != 0 ) MakeNoise( npc.WorldPosition );
		var trace = Scene.Trace.Ray( origin, aim ).IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger", "playerclip", "blakegrip" ).Run();
		var part = trace.Hit ? trace.GameObject : target;
		var vehicle = VehicleRoot( part );
		int tiles = Distance( npc.WorldPosition - WorldPosition, (vehicle.IsValid() ? vehicle : target).WorldPosition - WorldPosition );
		if ( Attack.Damage( tiles, ByteRoll(), ByteRoll ) is int amount )
		{
			if ( vehicle.IsValid() ) VehicleHit( vehicle, part, npc.GameObject, gun.GameObject, trace.EndPosition, amount );
			else if ( !trace.Hit || part == target || part?.GetComponentInParent<IDamageable>() == victim )
			{
				var hit = new DamageInfo( amount, npc.GameObject, gun.GameObject ) { Position = trace.EndPosition };
				hit.Tags.Add( "bullet" );
				victim.OnDamage( hit );
			}
		}
		if ( !npc.IsValid() || !IsValid ) return;
		PlayCue( ShotCue( gun.Rank ), npc.WorldPosition );
		PlayerShot( npc.GameObject, origin, aim );
	}

	internal void Fire( BlakeGun gun, PlayerController player, float cone )
	{
		PlayCue( ShotCue( gun.Rank ), player.WorldPosition );
		if ( gun.Rank != 0 ) MakeNoise( player.WorldPosition );
		var eye = player.EyePosition;
		var aim = player.EyeAngles;
		if ( gun.Rank == 4 )
		{
			Launch( player.GameObject, gun.GameObject, eye - Vector3.Up * 28, aim.Forward.WithZ( 0 ).Normal );
			return;
		}
		var trace = Scene.Trace.Ray( eye, eye + aim.Forward * 8192 ).IgnoreGameObjectHierarchy( player.GameObject )
			.WithoutTags( "trigger", "playerclip", "blakegrip" ).Run();
		PlayerShot( player.GameObject, gun.Muzzle( false ), trace.EndPosition );
		if ( FinishBulletShot( player.GameObject, gun.GameObject, aim.Forward, trace ) ) return;
		// Normal Sandbox characters use FindNearestTarget with both angle checks.
		// The visibility trace is only against the nearest candidate.
		float best = 8192 * 8192;
		Component target = null;
		Vector3 center = default;
		void Consider( Component other, Vector3 point )
		{
			var delta = point - eye;
			if ( delta.LengthSquared >= best || delta.WithZ( 0 ).LengthSquared <= 1 ) return;
			var angle = delta.EulerAngles;
			if ( MathF.Abs( MathF.IEEERemainder( angle.yaw - aim.yaw, 360 ) ) >= cone ||
				MathF.Abs( MathF.IEEERemainder( angle.pitch - aim.pitch, 360 ) ) >= cone ) return;
			target = other;
			best = delta.LengthSquared;
			center = point;
		}
		foreach ( var actor in Actors )
			if ( actor.IsValid() && actor.Shootable && !(gun.Rank < 2 && actor.Kind == "hangterrot") )
				Consider( actor, actor.Center );
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			if ( p != player && p.GetComponentInParent<IDamageable>() is { Health: > 0 } )
				Consider( p, p.WorldPosition + Vector3.Up * p.BodyHeight / 2 );
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc is not BlakeNpcTarget && npc.Health > 0 ) Consider( npc, npc.GameObject.GetBounds().Center );
		if ( !target.IsValid() || target.GetComponentInParent<IDamageable>() is not { } victim ) return;
		var tr = Scene.Trace.Ray( eye, center ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "playerclip", "blakegrip" ).Run();
		if ( tr.Hit && tr.GameObject?.GetComponentInParent<IDamageable>() != victim ) return;
		int tiles = Distance( player.WorldPosition - WorldPosition, target.WorldPosition - WorldPosition );
		if ( Attack.Damage( tiles, ByteRoll(), ByteRoll ) is not int amount ) return;
		if ( target is BlakeActor { State: "stand" } ) amount *= 2;
		var hit = new DamageInfo( amount, player.GameObject, gun.GameObject ) { Position = center };
		hit.Tags.Add( "bullet" );
		victim.OnDamage( hit );
	}
}
