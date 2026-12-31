using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed class WeaponBank
{
	const string PathBase = "entities/weapons/sote_blaster";
	internal static WeaponBank Current
	{
		get
		{
			var mount = Sandbox.Mounting.Directory.Get( "sote" );
			string path = "mount://sote/" + PathBase + ".prefab";
			if ( mount?.GetByPath( path ) is not Loader loader ) return null;
			if ( loader.Bank.Pistol == null && PrefabFile.Load( path ) == null ) return null;
			return loader.Bank.Retired ? null : loader.Bank;
		}
	}
	internal Model Pistol, Seeker;
	internal Model[][] Effects;
	internal bool Retired;
	internal readonly SoundEvent[] Audio = new SoundEvent[8];
	internal Vector3 Muzzle;
	internal AmmoHud Hud;
	readonly List<Resource> resources = new();
	internal static void Register( MountContext context )
	{
		var bank = new WeaponBank();
		int mode = 0;
		// Keep PC ammo and badge order independent of the numbered Sandbox keys.
		foreach ( var (name, title, key) in new[] { ("blaster","Blaster",2), ("pulse","Pulse Cannon",3),
			("flame","Flamethrower",4), ("seekers","Seekers",5), ("stunner","Stunner",2), ("disruptor","Disruptor",5) } )
			context.Add( ResourceType.PrefabFile, "entities/weapons/sote_" + name,
				new Loader( bank, mode++, "SOTE " + title, key ) { Tags = { "weapon" } } );
	}

	sealed class Loader( WeaponBank bank, int mode, string title, int key ) : ResourceLoader<GameMount>
	{
		internal WeaponBank Bank => bank;
		PrefabFile prefab;
		protected override object Load()
		{
			if ( IsShutdown || bank.Retired ) return null;
			if ( prefab != null ) return prefab;
			if ( bank.Pistol == null )
			{
				using var data = Host.OpenData( "DATA04.DLL" );
				using var exe = Host.OpenData( "Shadows.exe" );
				var level = LevelData.Read( data );
				var staged = new List<Resource>();
				var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/weapons", staged );
				var hud = new AmmoHud( exe );
				var effects = level.ReadEffects( meshes, "sote/weapons" );
				var seeker = level.ReadSeeker( meshes, "sote/weapons/seeker" );
				var audio = new SoundEvent[bank.Audio.Length];
				int index = 0;
				foreach ( var name in new[] { "pistol3","repeater_loop","falcfly","seeking","flmthrw2","disruptr","stunpu","ex-med1" } )
				{
					var sound = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
					if ( sound != null && sound.IsValid ) audio[index] = WeaponAudio.Create( sound, index );
					index++;
				}
				var pistol = level.BuildFootPistol( meshes, "sote/weapons/pistol", out var muzzle );
				if ( pistol == null ) return null;
				bank.resources.AddRange( staged );
				bank.Hud = hud;
				bank.Effects = effects;
				bank.Seeker = seeker;
				audio.CopyTo( bank.Audio, 0 );
				bank.Muzzle = muzzle;
				bank.Pistol = pistol;
			}
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title );
			using ( builder.Scope() )
			{
				var obj = new GameObject( true, title );
				obj.AddComponent<ModelRenderer>().Model = bank.Pistol;
				// Match the Sandbox USP pickup. Inventory owns the held/drop transition.
				obj.AddComponent<ModelCollider>().Model = bank.Pistol;
				obj.AddComponent<Rigidbody>();
				FootWeapon w = mode switch
				{
					0 => obj.AddComponent<SoteBlaster>(),
					1 => obj.AddComponent<SotePulse>(),
					2 => obj.AddComponent<SoteFlame>(),
					3 => obj.AddComponent<SoteSeekers>(),
					4 => obj.AddComponent<SoteStunner>(),
					_ => obj.AddComponent<SoteDisruptor>()
				};
				var preview = new GameObject( obj, true, "Thumbnail" );
				preview.LocalRotation = Rotation.From( 22, 70, 0 );
				preview.AddComponent<ThumbnailCamera>().FitToBounds = true;
				preview.AddComponent<WeaponBadge>();
				w.DisplayName = title;
				w.PreferredSlot = key - 1;
				if ( !Application.IsDedicatedServer ) w.DisplayIcon = Texture.Load( $"thumb:{Path}" );
				w.UsesAmmo = w.UsesClips = false;
				w.UsableByNpcs = true;
				if ( mode == 2 ) w.Npc = w.Npc with { MaxRange = EchoEncounter.FlameReach };
				w.PrimaryAutomatic = mode is 1 or 2;
				w.PrimaryDelay = 0;
				w.ViewModelPrefab = GameObject.GetPrefab( "weapons/usp/usp_vm.prefab" );
				w.WorldModelPrefab = GameObject.GetPrefab( "weapons/usp/usp_wm.prefab" );
				w.HoldType = "pistol_two_handed";
				w.HoldBone = "hold_r";
			}
			return prefab = builder.Create();
		}
		protected override void Shutdown()
		{
			if ( prefab != null ) PrefabBuilder.Destroy( prefab );
			prefab = null;
			bank.Retired = true;
			bank.Effects = null;
			bank.Seeker = null;
			System.Array.Clear( bank.Audio );
			bank.Hud = null;
			bank.Pistol = null;
			bank.resources.Clear();
			base.Shutdown();
		}
	}
}

public sealed class WeaponBadge : Component, Component.ExecuteInEditor
{
	// ThumbnailCamera renders a disposable editor scene. Keep the glyph
	// out of prefab bounds, spawn previews, pickups and equipped models.
	SpriteRenderer badge;
	protected override void OnPreRender()
	{
		if ( !Scene.IsEditor || badge.IsValid() ) return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() || camera.WorldRotation.Forward.Dot( WorldRotation.Forward ) < .99999f ) return;
		var gun = GetComponentInParent<FootWeapon>();
		if ( !gun.IsValid() || WeaponBank.Current?.Hud is not { } hud ) return;
		float depth = (camera.WorldPosition - gun.WorldPosition).Length * .45f;
		float half = depth * System.MathF.Tan( camera.FieldOfView * System.MathF.PI / 360 );
		var view = camera.WorldRotation;
		var glyph = new GameObject( GameObject, true, "Weapon glyph" );
		glyph.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		badge = glyph.AddComponent<SpriteRenderer>();
		badge.WorldPosition = camera.WorldPosition + view.Forward * depth + (view.Right * .59f - view.Up * .65f) * half;
		badge.WorldRotation = view;
		badge.Sprite = hud.Badges[gun.Mode];
		badge.Size = new Vector2( .72f, .6f ) * half;
		badge.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		badge.Lighting = badge.Shadows = false;
	}
}

// Each player inventory or NPC has one firing clock. Charges belong to player items.
public sealed class FootClock : Component
{
	internal float Last;
	internal ulong Frame = ulong.MaxValue;

	// Humn stores weapon angles across modes. 447092 writes them after the
	// current launch transform is copied, 44B6CC halves each above 0.3 degrees.
	internal float Pitch, Yaw;
	double remainder;
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || (System.MathF.Abs( Pitch ) <= .3f && System.MathF.Abs( Yaw ) <= .3f) ) return;
		if ( EchoEncounter.EffectDelta( ref remainder, Time.Delta ) == 0 ) return;
		if ( System.MathF.Abs( Pitch ) > .3f ) Pitch *= .5f;
		if ( System.MathF.Abs( Yaw ) > .3f ) Yaw *= .5f;
	}

	internal void Kick( EchoEncounter encounter, int mode )
	{
		// Jedi. Pulse halves both components (44724A, 4472A7).
		// The three Stunner rings do not write new angles.
		if ( mode == 4 ) return;
		float scale = mode == 1 ? 1 : 2;
		Yaw = (encounter.Roll() * 2 - 1) * scale;
		Pitch = (encounter.Roll() * 2 - 1) * scale;
		remainder = 0;
	}
}

public abstract class FootWeapon : PistolModeWeapon
{
	public int Mode { get; }
	[Sync( SyncFlags.FromHost )] public float Charge { get; private set; }

	// Only new items receive a box. Equipping or picking up a dropped item keeps its charge.
	protected FootWeapon( int mode )
	{
		Mode = mode;
		Charge = StartingCharge( mode );
	}

	static int StartingCharge( int mode ) =>
		mode == 0 ? 100 : PickupGrant.Amount( 12 + mode, 0, LevelData.PickupDifficulty );

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return false;
		// Pickup parents a new prefab before Add. A world drop is still unparented.
		// Each mode has its own type. Avoid allocating Inventory.Items on repeated
		// touches of a refused drop. Include holstered weapons in the lookup.
		var carried = inventory.Components.Get( GetType(), FindMode.EverythingInSelfAndDescendants ) as FootWeapon;
		if ( carried != null && (carried == this || carried.GameObject.IsDestroyed || carried.Inventory != inventory) )
			carried = PickupGrant.Find( inventory, Mode, this );
		if ( !carried.IsValid() ) return base.OnAdding( inventory );
		if ( Mode == 0 || inventory.GetComponent<PlayerController>() is not { } player ) return false;
		int amount = StartingCharge( Mode );
		if ( !carried.Collect( amount ) ) return false;
		GameObject.Destroy();
		PickupFeedback.Send( player, 12 + Mode, amount, false );
		return false; // Consumed as ammo. Do not equip the destroyed duplicate.
	}

	internal bool Collect( int amount )
	{
		if ( !Networking.IsHost || Mode == 0 || Charge >= 200 ) return false;
		Charge = System.MathF.Min( 200, Charge + amount );
		return true;
	}
	internal bool EquippedBy( PlayerController player ) => IsActive && Owner.IsValid() && Owner.GameObject == player.GameObject;
	public int Fired { get; private set; }
	WeaponLoop loop;
	FootAmmo.EnergyFrame energy;
	FootAmmo.FlameClock flameClock;
	EchoEncounter encounter;
	Connection remoteTrigger;
	bool sendingHold;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var model = GetComponent<ModelRenderer>( true );
		if ( model.IsValid() ) model.Enabled = !Inventory.IsValid() && Holder is not BaseCombatNpc;
		loop.Update( IsActive );
		if ( Networking.IsHost && Mode == 0 ) Recharge();
		if ( sendingHold && (!IsActive || !Owner.IsValid() || !Input.Down( "attack1" )) ) ReleaseTrigger();
		if ( remoteTrigger != null )
		{
			if ( !Networking.IsHost || !Owner.IsValid() || Owner.Network.Owner != remoteTrigger ||
				!remoteTrigger.IsActive || !Inventory.IsValid() || !IsActive || Inventory.ActiveItem != this || Charge <= 0 )
				remoteTrigger = null;
			else Shoot();
		}
	}

	float Recharge()
	{
		float charge = Charge;
		float before = energy.Begin( Application.FrameCount, Time.Now, Time.Delta, ref charge );
		if ( Charge != charge ) Charge = charge;
		return before;
	}

	protected override void OnDisabled()
	{
		ReleaseTrigger();
		loop.Stop();
		if ( encounter.IsValid() ) encounter.Weapons--;
		encounter = null;
		base.OnDisabled();
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !IsActive || ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) == "False" ||
			ConsoleSystem.GetValue( "sandbox.hud_ammo", "True" ) == "False" ) return;
		WeaponBank.Current?.Hud?.Draw( painter, Mode, Charge );
	}

	public override void PrimaryAttack()
	{
		if ( Holder is BaseCombatNpc npc )
		{
			if ( Networking.IsHost && npc.Weapon == this && npc.Health > 0 ) Shoot( npc );
			return;
		}
		if ( !Owner.IsValid() || !IsActive || !Inventory.IsValid() ) return;
		if ( Networking.IsHost ) Shoot();
		else if ( !sendingHold )
		{
			sendingHold = PrimaryAutomatic;
			RequestShot( true );
		}
	}

	void ReleaseTrigger()
	{
		remoteTrigger = null;
		if ( !sendingHold ) return;
		sendingHold = false;
		if ( !Networking.IsHost && Network.Active ) RequestShot( false );
	}

	// Transport trigger edges, not a frame stream. Coalesced packets cannot
	// determine the number of flame or pulse emissions while the trigger is held.
	[Rpc.Host( NetFlags.Reliable )]
	void RequestShot( bool pressed )
	{
		if ( !pressed )
		{
			if ( remoteTrigger == Rpc.Caller ) remoteTrigger = null;
			return;
		}
		if ( !Owner.IsValid() || Owner.Network.Owner != Rpc.Caller || !Inventory.IsValid() ||
			!IsActive || Inventory.ActiveItem != this ) return;
		if ( PrimaryAutomatic ) remoteTrigger = Rpc.Caller;
		Shoot();
	}

	// The encounter pool is deliberately local. Send the resolved launch once,
	// including the server roll and lock, never an instruction to deal damage.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void AnimateShot( GameObject shooter, Vector3 origin, Vector3 direction, Vector3 velocity,
		float forward, Component target, bool depleted )
	{
		// Queue the holder gesture on each peer and animate the visible pistol.
		PostWeaponEvent( WeaponEvents.Attack );
		if ( !Application.IsDedicatedServer )
		{
			WeaponModel?.OnAttack();
			WorldAttack();
		}
		if ( WeaponBank.Current is not { } assets ) return;
		if ( !Networking.IsHost && shooter.IsValid() )
		{
			var sceneShots = EchoEncounter.Join( this, null );
			if ( !sceneShots.IsValid() ) return;
			if ( Mode == 0 ) sceneShots.LaunchBolt( shooter, origin, direction, 200, 0, 30, 5, EchoEncounter.ShotKind.Blaster, forward );
			else sceneShots.LaunchSpecial( assets, Mode, shooter, origin, direction, velocity, forward, target );
		}
		PlayShot( assets, origin, depleted );
	}

	void Shoot( BaseCombatNpc npc = null )
	{
		var assets = WeaponBank.Current;
		if ( assets == null || (npc == null && Inventory.ActiveItem != this) ) return;
		var owner = npc != null ? npc.GameObject : Owner.GameObject;
		if ( !encounter.IsValid() )
		{
			encounter = EchoEncounter.Join( this, null );
			if ( !encounter.IsValid() ) return;
			encounter.Weapons++;
		}
		var clock = (npc != null ? owner : Inventory.GameObject).GetOrAddComponent<FootClock>();
		if ( clock.Frame == Application.FrameCount ) return;
		clock.Frame = Application.FrameCount;
		float elapsed = Time.Now - clock.Last;
		float amount = npc != null ? 100 : Mode == 0 ? Recharge() : Charge;
		bool suppressed = Mode is 2 or 5 && encounter.SuppressesFire( owner );
		double delta = Time.Delta;
		if ( Mode == 2 && !suppressed )
		{
			delta = flameClock.Step( Time.NowDouble, Time.Delta );
			if ( delta == 0 ) return;
		}
		bool emitted = FootAmmo.Fire( Mode, ref amount, ref elapsed, delta, suppressed, out float damage );
		clock.Last = Time.Now - elapsed;
		if ( !emitted )
		{
			if ( suppressed && amount >= (Mode == 2 ? float.Epsilon : 1) ) encounter.Water?.BlockedShot( owner );
			return;
		}
		if ( npc == null ) Charge = System.Math.Max( 0, amount );
		// A remote player must never use the host viewing camera.
		var aim = npc == null && Owner.IsProxy && owner.GetComponent<PlayerController>() is { } remote
			? remote.EyeTransform.ForwardRay : AimRay;
		var muzzle = GetMuzzleTransform().Position;
		var clearance = Scene.Trace.Ray( aim.Position, muzzle ).UseHitboxes().IgnoreGameObjectHierarchy( owner ).Run();
		bool blocked = clearance.Hit || clearance.StartedSolid;
		var origin = blocked ? aim.Position : muzzle;
		var direction = blocked ? muzzle - aim.Position : encounter.AimDirection( owner, aim, origin );
		if ( !blocked && (clock.Pitch != 0 || clock.Yaw != 0) )
			direction = (Rotation.LookAt( direction ) * Rotation.From( clock.Pitch, clock.Yaw, 0 )).Forward;
		clock.Kick( encounter, Mode );
		Vector3 velocity = default;
		Component target = null;
		float forward;
		if ( Mode == 0 )
		{
			forward = EchoEncounter.LaunchSpeed( owner );
			encounter.LaunchBolt( owner, origin, direction.Normal, 200, damage, 30, 5, EchoEncounter.ShotKind.Blaster, forward );
		}
		else (velocity, forward, target) = encounter.Special( assets, Mode, owner, origin, direction.Normal );
		if ( npc != null || !ImperialTargets.IgnorePlayers ) encounter.Noise( origin, 8100 );
		Fired++;
		AnimateShot( owner, origin, direction.Normal, velocity, forward, target, npc == null && Charge <= 0 );
		if ( npc != null )
		{
			// Sandbox USP spacing for single-trigger pistols. Keep the native
			// burst/rest schedule and the automatic and seeker clocks.
			if ( Mode is 0 or 4 or 5 ) SetNextPrimaryFire( .1f );
			return;
		}
		if ( Charge <= 0 )
			foreach ( var item in Inventory.Items )
				if ( item is SoteBlaster blaster ) { Inventory.Switch( blaster, false ); break; }
	}

	void PlayShot( WeaponBank assets, Vector3 origin, bool depleted )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Mode is 1 or 2 )
		{
			// A late broadcast must not leave a loop on a disabled weapon.
			if ( Active ) loop.Refresh( assets, Mode, origin );
		}
		else if ( Mode != 3 && assets.Audio[Mode] != null ) Sound.Play( assets.Audio[Mode], origin );
		if ( !depleted ) return;
		loop.Stop();
		if ( assets.Audio[6] != null ) Sound.Play( assets.Audio[6], origin );
	}

	// 44734E and 447601 request looping samples 55 and 33. 46F9C2 refreshes
	// an existing voice. Keep it local to this weapon on each listening peer.
	struct WeaponLoop
	{
		WeaponBank bank;
		SoundHandle handle;
		int volume;
		ulong refreshed;

		internal void Refresh( WeaponBank assets, int mode, Vector3 origin )
		{
			if ( bank != assets || assets.Retired || handle?.IsStopped == true ) Stop();
			if ( assets.Retired || assets.Audio[mode] is not { } sound ) return;
			handle ??= Sound.Play( sound, origin );
			if ( handle == null ) return;
			bank = assets;
			refreshed = Application.FrameCount;
			volume = mode == 1 ? 28000 : 22000;
			handle.Position = origin;
			handle.Pitch = mode == 1 ? 1f : .2f;
			handle.Volume = WeaponAudio.Gain( volume );
		}

		internal void Update( bool active )
		{
			if ( handle == null ) return;
			if ( !active || bank.Retired || handle.IsStopped ) { Stop(); return; }
			// 46F6E0 decays before fire refresh, 46F730 retires at zero.
			if ( refreshed == Application.FrameCount ) return;
			volume = (int)(volume - 24000.0 * Time.Delta);
			if ( volume <= 0 ) Stop();
			else handle.Volume = WeaponAudio.Gain( volume );
		}

		internal void Stop()
		{
			handle?.Stop();
			this = default;
		}
	}
}

public sealed class SoteBlaster() : FootWeapon( 0 ) { }
public sealed class SotePulse() : FootWeapon( 1 ) { }
public sealed class SoteFlame() : FootWeapon( 2 ) { }
public sealed class SoteSeekers() : FootWeapon( 3 ) { }
public sealed class SoteStunner() : FootWeapon( 4 ) { }
public sealed class SoteDisruptor() : FootWeapon( 5 ) { }
