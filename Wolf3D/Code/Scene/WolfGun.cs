using System;
using Sandbox;
using Sandbox.Npcs;
using System.Linq;
using static Wolf3D.ClassicMap;

namespace Wolf3D;

// Inventory owns the items and the active selection. Only the owner reports
// button edges. The scene host resolves timing, ammo, hits, noise and drops.
public sealed class WolfGun : BaseCombatWeapon
{
	[Property] public bool FromSpear { get; set; }
	[Property] public int Tier { get; set; }
	[Sync( SyncFlags.FromHost )] public int Rounds { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Score { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Lives { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Face { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Frame { get; internal set; }
	internal bool Down, Pressed, ReserveIssued;
	WolfWorld world;
	float npcReady;
	internal float HalfCone { get; private set; } = 9;
	// GetRenderedWeaponVoxelMuzzle uses the observer's current hand pose.
	internal Vector3 RenderedMuzzle( Vector3 fallback )
	{
		if ( !WorldModel.IsValid() || !WorldModel.Active ) return fallback;
		var profile = HandArt.Profile( Tier );
		return WorldModel.WorldTransform.PointToWorld( HandModel.Point( Tier, profile.MuzzleX, profile.MuzzleY, 0 ) );
	}
	internal Vector3 Muzzle( BaseNpc npc = null )
	{
		var profile = HandArt.Profile( Tier );
		var hand = HolderRenderer.IsValid() ? HolderRenderer.GetBoneObject( HoldBone ) : null;
		if ( !hand.IsValid() && npc.IsValid() ) return npc.EyePosition;
		var pos = hand.IsValid() ? hand.WorldPosition : Owner.EyePosition + Owner.WorldRotation.Forward * 12 - Vector3.Up * 10;
		var rot = hand.IsValid() ? hand.WorldRotation : Owner.WorldRotation;
		return pos + rot * HandModel.InHand( Tier ) * HandModel.Point( Tier, profile.MuzzleX, profile.MuzzleY, 0 );
	}
	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		if ( Application.IsHeadless || WorldModel.IsValid() || !HolderRenderer.IsValid() ) return;
		var hand = HolderRenderer.GetBoneObject( HoldBone );
		if ( !hand.IsValid() ) return;
		var obj = new GameObject( hand, true, "Held Wolf3D weapon" );
		obj.LocalRotation = HandModel.InHand( Tier );
		obj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		obj.AddComponent<ModelRenderer>().Model = Model.Load( $"mount://{(FromSpear ? "spear" : "wolf3d")}/held/{Tier}.vmdl" );
		WorldModel = obj;
	}
	[Property] public ModelRenderer PickupArt { get; set; }
	protected override void OnStart()
	{
		base.OnStart();
		if ( Networking.IsHost ) world = WolfWorld.ForInventory( this, FromSpear );
		UpdatePickupArt();
	}
	void UpdatePickupArt()
	{
		if ( PickupArt.IsValid() && PickupArt.Enabled == IsHeld ) PickupArt.Enabled = !IsHeld;
	}
	bool last;
	public override bool CanSecondaryAttack() => false;
	// Native duplicate donation uses Sandbox ammo types. Wolf guns share the
	// player's DOS reserve instead. Leave first acquisitions and NPCs to Sandbox.
	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Tier > 0 && !IsHeld && Networking.IsHost && inventory.GetComponent<PlayerController>() is { } player )
		{
			foreach ( var item in inventory.Items )
			{
				if ( item is not WolfGun owned || owned == this || owned.Tier != Tier ) continue;
				var host = world.IsValid() ? world : owned.world;
				if ( host.IsValid() && !GameObject.IsDestroyed && host.TakeDuplicate( player, Tier ) )
					GameObject.Destroy();
				return false;
			}
		}
		return base.OnAdding( inventory );
	}
	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !base.OnDrop() ) return false;
		last = Down = Pressed = false;
		npcReady = 0;
		if ( Networking.IsHost )
		{
			if ( player.IsValid() ) ReserveIssued = true;
			Rounds = Score = Lives = Face = Frame = 0;
		}
		// NPC drops already use the hand transform supplied by Sandbox.
		if ( player.IsValid() )
		{
			WorldPosition = player.EyePosition - Vector3.Up * 12;
			WorldRotation = Rotation.FromYaw( player.EyeAngles.yaw );
			if ( GetComponent<Rigidbody>( true ) is { } body )
				body.Velocity = player.Velocity + player.EyeAngles.Forward * 200 + Vector3.Up * 100;
		}
		return true;
	}
	// Let the holder's other mounted games hear a fired shot, including misses.
	internal void ReportGunfire() => PostWeaponEvent( WeaponEvents.Attack );

	// gmWolf3d emits on CHAN_WEAPON per SWEP. A new shot replaces only
	// this gun's tail, even when another gun uses the same shared sample.
	SoundHandle fireSound;
	internal void PlayFireSound( SoundEvent cue, Vector3 position )
	{
		if ( fireSound.IsValid() ) fireSound.Stop( 0 );
		fireSound = Sound.Play( cue, position );
	}

	protected override void OnDestroy()
	{
		if ( fireSound.IsValid() ) fireSound.Stop( 0 );
		fireSound = null;
		base.OnDestroy();
	}

	public override void PrimaryAttack()
	{
		if ( Holder is BaseNpc npc )
		{
			if ( !Networking.IsHost || !IsHeld || !world.IsValid() || world.Simulation == null ||
				npc.Health <= 0 || Time.Now < npcReady || Inventory?.ActiveItem != this ) return;
			npcReady = Time.Now + PrimaryDelay;
			var fight = npc.ActiveSchedule as Sandbox.Npcs.Schedules.CombatEngageSchedule;
			world.NpcWeaponShot( this, npc, fight?.Target );
			return;
		}
		if ( !Owner.IsValid() || Owner.GetComponent<BaseInventoryComponent>()?.ActiveItem != this || IsProxy ) return;
		last = true;
		if ( Networking.IsHost ) SetButton( true );
		else Button( true, Preferences.FieldOfView );
	}
	protected override bool WantsPrimaryAttack() => false;
	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdatePickupArt();
		if ( IsProxy || !IsHeld || !Owner.IsValid() || Owner.GetComponent<BaseInventoryComponent>()?.ActiveItem != this ) return;
		bool attack = Input.Down( "attack1" );
		if ( last == attack ) return;
		last = attack;
		if ( attack ) PrimaryAttack();
		else if ( Networking.IsHost ) SetButton( false );
		else Button( false, Preferences.FieldOfView );
	}
	[Rpc.Host]
	void Button( bool down, float fov )
	{
		if ( !Owner.IsValid() || Owner.Network.Owner != Rpc.Caller || !IsHeld ||
			Owner.GetComponent<BaseInventoryComponent>()?.ActiveItem != this || !float.IsFinite( fov ) ) return;
		HalfCone = Math.Clamp( fov, 1, 120 ) * 0.1f;
		SetButton( down );
	}
	internal void SetButton( bool value )
	{
		if ( Owner.IsValid() && !Owner.IsProxy ) HalfCone = Preferences.FieldOfView * 0.1f;
		if ( value && !Down ) Pressed = true;
		Down = value;
	}
	protected override void OnHolstered()
	{
		last = Down = Pressed = false;
		base.OnHolstered();
	}

	// PLAYER_ATTACK1. ShootEffects assumes the owner already predicted the shot.
	// Our DOS clock resolves it on the host, so include the owner in the gesture.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void AttackGesture()
	{
		if ( Application.IsHeadless || !IsHeld || Inventory?.ActiveItem != this || !HolderRenderer.IsValid() ) return;
		HolderRenderer.Animation.Parameters.TryTrigger( "b_attack" );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center ) { }
	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( !Owner.IsValid() || Owner.GetComponentInParent<IDamageable>() == null ) return;
		if ( !world.IsValid() ) world = Scene.GetAllComponents<WolfWorld>().FirstOrDefault();
		if ( world.IsValid() ) world.DrawEquipment( painter, this, Owner );
	}
}

public sealed partial class WolfWorld
{
	[ConVar( "wolf3d_hud_size", ConVarFlags.Saved )] public static int HudSize { get; set; } = 75;
	readonly Texture[] bar = new Texture[138], hands = new Texture[20];

	void LoadHud()
	{
		for ( int i = 86; i <= (Spear ? 137 : 132); i++ )
			if ( i == 86 || i >= 91 ) bar[i] = Texture.Load( $"mount://{MountId}/hud/{i}.vtex", false );
		for ( int i = 0; i < 20; i++ ) hands[i] = Texture.Load( $"mount://{MountId}/sprites/{(Spear ? 401 : 416) + i:D3}.vtex", false );
	}

	internal void DrawEquipment( Painter painter, WolfGun gun, PlayerController player )
	{
		if ( hands[0] == null ) return;
		float width = Screen.Width, height = Screen.Height;
		bool draw = ConsoleSystem.GetValue( "sandbox.hud_draw" ) is not ("0" or "false" or "False");
		float scale = width / 320 * (HudSize is 100 or 85 or 75 or 60 or 50 ? HudSize : 75) / 100;
		float left = (width - 320 * scale) / 2, top = height - (draw ? 40 * scale : 0);
		const Sandbox.Rendering.FilterMode filter = Sandbox.Rendering.FilterMode.Point;
		if ( !player.ThirdPerson )
		{
			float size = MathF.Floor( height * 0.75f );
			painter.Texture( hands[5 * gun.Tier + gun.Frame], new Rect( (width - size) / 2, top - size, size, size ), Color.White, filter );
		}
		if ( !draw ) return;
		void Pic( Painter painter, int i, int x, int y )
		{
			var t = bar[i];
			painter.Texture( t, new Rect( left + x * scale, top + y * scale, t.Width * scale, t.Height * scale ), Color.White, filter );
		}
		void Number( Painter painter, int n, int x, int places )
		{
			for ( int j = places - 1; j >= 0; j-- )
			{
				Pic( painter, n < 0 ? 98 : 99 + n % 10, x + j * 8, 16 );
				n = n < 10 ? -1 : n / 10;
			}
		}
		int hp = (int)player.GetComponentInParent<IDamageable>().Health;
		Pic( painter, 86, 0, 0 );
		Pic( painter, 91 + gun.Tier, 256, 8 );
		Pic( painter, (Keys & 1) == 0 ? 95 : 96, 240, 4 );
		Pic( painter, (Keys & 2) == 0 ? 95 : 97, 240, 20 );
		Number( painter, FloorNumber, 16, 2 ); Number( painter, gun.Score, 48, 6 ); Number( painter, gun.Lives, 112, 1 );
		if ( ConsoleSystem.GetValue( "sandbox.hud_health" ) is not ("0" or "false" or "False") )
		{
			Pic( painter, hp <= 0 ? 130 : gun.Face == -2 ? 137 : gun.Face <= -3 ? 135 + (-gun.Face - 3) : gun.Face == -1 ? 131 : 109 + 3 * ((100 - Math.Clamp( hp, 1, 100 )) / 16) + gun.Face, 136, 4 );
			Number( painter, Math.Max( 0, hp ), 168, 3 );
		}
		if ( ConsoleSystem.GetValue( "sandbox.hud_ammo" ) is not ("0" or "false" or "False") ) Number( painter, gun.Rounds, 216, 2 );
	}
}
