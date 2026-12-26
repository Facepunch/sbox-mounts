using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

// One per combat scene. Only the host advances the encounters. The player
// controller, collision traces and presentation belong to Sandbox.
public sealed partial class EchoEncounter : Component
{
	[Property] public int Level { get; set; }
	internal EchoControl[] Controls;
	internal CampaignMotion Motion;
	// The map loads before network actors on guests. Bind host-only script
	// receivers from their forward encounter links after deserialization.
	internal EchoWalker Walker { get; set; }
	[Property] public Model[] Impacts { get; set; }
	[Property] public Model Bolt { get; set; }
	internal System.Collections.Generic.List<EchoCombat> Actors { get; } = new();

	internal GallBoss Fett { get; set; }
	internal GallBoss Slave { get; set; }
	internal int MenuHunters;
	internal int OrdUsers, MenuWalkers, MenuBosses, MenuGuns, Weapons;
	internal static EchoEncounter Join( Component actor, TroopBank bank )
	{
		var encounter = ForScene( actor.Scene, bank );
		if ( !encounter.IsValid() ) return null;
		if ( actor is EchoCombat troop ) encounter.Actors.Add( troop );
		else if ( actor is EchoWalker ) encounter.MenuWalkers++;
		return encounter;
	}

	internal static EchoEncounter ForScene( Scene scene, TroopBank bank = null )
	{
		var encounter = scene.GetAllComponents<EchoEncounter>().FirstOrDefault();
		if ( !encounter.IsValid() )
		{
			bank ??= TroopBank.Projectiles();
			if ( bank?.Bolt == null || bank.Impacts == null ) return null;
			var root = scene.CreateObject( false );
			root.Name = "SOTE combat";
			root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			encounter = root.AddComponent<EchoEncounter>();
			encounter.Bolt = bank.Bolt;
			encounter.Impacts = bank.Impacts;
			root.Enabled = true;
		}
		return encounter;
	}
	internal PlayerController Player { get; private set; }
	// Keep the campaign passenger and the live player used by AI independent.
	// A manually spawned actor can share this encounter without using either gate.
	internal PlayerController CombatPlayer { get; private set; }
	// 449448 reads the current region. A descending replicated lift can
	// reach its stop before the proxy reports ground contact. Resolve the
	// first actual surface below the rider within the authored stroke.
	bool AboveLift( PlayerController pc, LevelData.Control source )
	{
		float low = 0, high = 0;
		foreach ( float stop in source.Stops )
		{
			low = System.MathF.Min( low, stop );
			high = System.MathF.Max( high, stop );
		}
		var from = pc.WorldPosition;
		var hit = Scene.Trace.Ray( from, from - Vector3.Up * ((high - low) * PcMeshes.Scale) )
			.WithoutTags( "player", "npc" ).Run();
		return hit.Hit && !hit.StartedSolid && hit.GameObject.IsValid() &&
			hit.GameObject.GetComponent<EchoFloor>()?.Region == source.RegionId;
	}

	internal static bool Living( PlayerController player ) => player.IsValid() && player.Active &&
		player.GameObject.GetComponentInParent<IDamageable>() is { Health: > 0 };

	void UpdateCombatPlayer()
	{
		// Player was just resolved from this scene. An empty scene needs no second scan.
		if ( !Player.IsValid() ) CombatPlayer = null;
		else if ( Living( Player ) ) CombatPlayer = Player;
		else if ( !Living( CombatPlayer ) )
			CombatPlayer = Scene.GetAllComponents<PlayerController>().FirstOrDefault( Living );
	}
	LevelData.FogView playerProfile;
	internal SewerWater Water => Level == 25 ? GetComponentInParent<SewerWater>() : null;
	internal bool SuppressesFire( GameObject owner ) => Level == 25 ? Water?.Submerged( owner ) == true : Player.IsValid() && Player.GameObject == owner &&
		playerProfile?.SuppressesFire( Player.EyePosition.z / PcMeshes.Scale ) == true;
	internal float HumanProvoked, TrooperProvoked;
	const int PatrolStart = (int)Cue.TripodDeath + 1;
	readonly SoundEvent[] effects = new SoundEvent[PatrolStart + 2];
	internal enum Cue { Shot, Roar, BeastDeath, Door, Latch, ImpactSound, Explosion, Cannons, Step, TripodDeath }

	SoundHandle music;
	internal void Music( string track )
	{
		music?.Stop();
		music = StartMusic( track );
	}

	internal static SoundHandle StartMusic( string track )
	{
		var song = SoundFile.Load( $"mount://sote/music/track{track}.vsnd" );
		if ( song == null || !song.IsValid ) return null;
		var handle = Sound.Play( new SoundEvent { Sounds = [song], UI = true } );
		if ( handle != null ) handle.ListenLocal = true;
		return handle;
	}

	internal SoundHandle Play( Cue cue, Vector3 position )
	{
		var sound = effects[(int)cue];
		if ( sound == null ) return null;
		// 47C53E plays the switch at fixed pitch and gain without a spatial origin.
		if ( cue == Cue.Latch )
		{
			var latch = Sound.Play( sound );
			latch.Pitch = .25f;
			latch.Volume = 30000f / 32700;
			return latch;
		}
		var handle = Sound.Play( sound, position );
		handle.Pitch = cue switch
		{
			Cue.Shot => 0.8f + Roll() * 0.4f, Cue.Roar => 0.7f + Roll() * 0.6f,
			Cue.Door or Cue.ImpactSound or Cue.Explosion => 1,
			Cue.TripodDeath => .2f, Cue.Step => 0.75f, Cue.Cannons => 0.5f, Cue.BeastDeath => 0.75f, _ => 0.9f + Roll() * 0.2f
		};
		return handle;
	}

	int randomState, cursor;
	// Per-encounter scratch. Only the current pass's indices are meaningful.
	readonly (float Distance, int Index)[] nearest = new (float, int)[6];

	readonly NpcFx.Flash[] flashes = new NpcFx.Flash[12];
	int flashIndex;

	internal void HitEffect( in DamageInfo hit )
	{
		if ( ImpactNormal( hit, out var normal ) ) SurfaceImpact( hit.Position, normal );
	}

	internal static bool ImpactNormal( in DamageInfo hit, out Vector3 normal )
	{
		normal = default;
		if ( hit.Attacker.IsValid() && hit.Attacker.GetComponentInParent<EchoCombat>() is { Beast: true } ) return false;
		if ( hit.Tags.Has( "sote_effect" ) ) return false;
		normal = hit.Normal.LengthSquared > 0 ? hit.Normal : (hit.Origin - hit.Position).Normal;
		return true;
	}

	void SurfaceImpact( Vector3 point, Vector3 normal, Surface surface = null )
	{
		Play( Cue.ImpactSound, point );
		FlashAt( point, normal, 1, surface: surface );
	}

	internal bool PatrolRange( Vector3 delta )
	{
		float range = .7f * aimFar * PcMeshes.Scale;
		return delta.LengthSquared < range * range;
	}

	internal SoundHandle PatrolSound( int id, Vector3 position, float pitch, float volume )
	{
		var sound = effects[id switch
		{
			24 => PatrolStart, 52 => PatrolStart + 1, 53 => (int)Cue.Shot,
			32 => (int)Cue.ImpactSound, 29 => (int)Cue.Explosion,
			_ => throw new ArgumentOutOfRangeException( nameof(id) )
		}];
		if ( sound == null ) return null;
		var handle = Sound.Play( sound, position );
		handle.Pitch = pitch;
		handle.Volume = volume / 32700;
		return handle;
	}

	internal void PatrolImpact( Vector3 point, Vector3 origin, bool lethal )
	{
		var normal = point == origin ? Vector3.Up : (origin - point).Normal;
		PatrolSound( 32, origin, 1, 30000 );
		FlashAt( point, normal, 4 + Roll() );
		if ( !lethal ) return;
		FlashAt( point, normal, 15 + Roll() );
		PatrolSound( 29, origin, .8f, 30000 );
	}

	internal void PalaceBlast( EchoCombat actor )
	{
		var origin = actor.WorldPosition;
		NpcFx.SoundAt( actor, 29, origin, .8f, 31000 );
		var point = origin + Vector3.Up * (4 * PcMeshes.Scale);
		NpcFx.Emit( actor, point, 10 + 3 * Roll(), 0 );
	}

	// 402866 routes ATST and ATAT hits to Expl groups 1 and 2.
	// 4029C3 rolls the size after hit resolution. 48B620 attaches a
	// surface flash to its moving frame when one is provided.
	void BlasterImpact( GameObject hit, Vector3 point, Vector3 normal, Surface surface )
	{
		// 4029AD uses a quieter hit than the other users of this sample.
		if ( Play( Cue.ImpactSound, point ) is { } sound ) sound.Volume = WeaponAudio.Gain( 17000 );
		int family = 0;
		GameObject attachment = null;
		if ( hit.IsValid() )
		{
			if ( hit.GetComponentInParent<EchoZone>().IsValid() ) family = 1;
			else if ( hit.GetComponentInParent<HothZone>().IsValid() ) family = 2;
			else if ( hit.GetComponentInParent<IDamageable>() == null &&
				(hit.GetComponentInParent<EchoControl>().IsValid() || hit.GetComponentInParent<Rigidbody>().IsValid()) )
				attachment = hit;
		}
		FlashAt( point + normal * (.05f * PcMeshes.Scale), normal, 1.5f + Roll(), family, attachment, surface );
	}

	Model[] FlashFrames( int family ) => family == 0 ? Impacts : WeaponBank.Current?.Effects?[family];

	internal void CreatureBurst( Vector3 point )
	{
		if ( Level != 25 ) return;
		if ( Networking.IsHost && Motion.IsValid() ) Motion.SewerBurst( point );
		if ( !Scene.Camera.IsValid() ) return;
		var normal = (point - Scene.Camera.WorldPosition).Normal;
		point += normal * (.05f * PcMeshes.Scale);
		ActorFlash( point, normal, 12, .6f, new Vector4( 8,16,8,255 ) / 255f, 1, true );
		ActorFlash( point, normal, 12, 5, new Vector4( 8,16,8,40 ) / 255f, 1, true );
	}

	void FlashAt( Vector3 point, Vector3 normal, float size, int family = 0, GameObject attachment = null, Surface surface = null )
	{
		var frames = FlashFrames( family );
		if ( frames == null || frames.Length == 0 ) return;
		ref var fx = ref flashes[flashIndex];
		flashIndex = (flashIndex + 1) % flashes.Length;
		fx.Begin( GameObject, frames, point, normal, size, family, attachment, 0, default, default, 1 );
		// Draw over translucent glass, still testing opaque depth. The next
		// impact may reuse this renderer on a different surface.
		if ( fx.Renderer.SceneObject is {} sceneObject )
			sceneObject.RenderLayer = surface?.AudioSurface == AudioSurface.Glass
				? SceneRenderLayer.OverlayWithDepth : SceneRenderLayer.Default;
	}

	// 49CEE7 and 40121A. Echo's class-zero shots wrap at 19. The remaining
	// Blst slots belong to other classes, including the last two at 38..39.
	internal enum ShotKind { Bolt, Train, Blaster }

	// DATA04/05 Blst child transform. BuildBolt shares the unscaled unit mesh.
	static Vector3 BoltScale( float length ) => new( .1f, length, .1f );

	// Sandbox on-foot weapons inherit forward speed once, in world units/s.
	// Use view yaw so jump velocity and strafing can't steer or slow a shot.
	internal static float LaunchSpeed( GameObject owner )
	{
		var player = owner.GetComponent<PlayerController>();
		if ( !player.IsValid() || !player.Body.IsValid() ) return 0;
		var forward = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
		return Math.Max( 0, Vector3.Dot( player.Body.Velocity, forward ) );
	}

	struct Shot
	{
		internal GameObject Visual;
		internal GameObject Owner;
		internal Vector3 Position, Direction;
		// Position tracks the leading tip. Trail is in Sandbox units.
		internal float Life, Speed, ForwardSpeed, Damage, Trail;
		internal ShotKind Kind;
		internal bool Initial, Contracting;

		internal void Release()
		{
			Visual.Enabled = false;
			Life = 0;
			Owner = null;
		}

		internal void DrawBeam()
		{
			Visual.WorldPosition = Position - Direction * Trail;
			Visual.WorldScale = BoltScale( Trail / PcMeshes.Scale );
			Visual.Enabled = true;
		}
	}
	readonly Shot[] pool = new Shot[19];

	internal void RefreshShots( TroopBank bank = null )
	{
		if ( Level != 0 ) return;
		bank = TroopBank.Projectiles() ?? bank;
		if ( bank?.Bolt == null || bank.Impacts == null || Bolt == bank.Bolt ) return;
		Bolt = bank.Bolt;
		Impacts = bank.Impacts;
		foreach ( var shot in pool )
			if ( shot.Visual.IsValid() ) shot.Visual.GetComponent<ModelRenderer>( true ).Model = Bolt;
		foreach ( var fx in flashes )
			if ( fx.Family == 0 && fx.Renderer.IsValid() ) fx.Renderer.Model = Impacts[Math.Max( 0, (int)(fx.TimeLeft / .05f) ) % Impacts.Length];
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		bool localWorld = GameObject.NetworkMode == NetworkMode.Never && Level is 4 or 5 or 14 or 15;
		if ( Networking.IsHost && Level is 25 or 26 or 27 && Campaign )
			Motion = CampaignMotion.Create( this );
		var sources = Networking.IsHost || localWorld ? EchoBase.Logic( Level, Campaign ) : null;
		if ( sources != null )
		{
			if ( localWorld && Networking.IsHost ) Motion = CampaignMotion.Create( this );
			Controls = new EchoControl[sources.Length];
			foreach ( var control in Scene.GetAllComponents<EchoControl>() )
			{
				if ( control.Encounter != this ) continue;
				Controls[control.Index] = control;
				control.Bind( sources[control.Index] );
			}
		}
		int index = 0;
		void LoadCue( string file )
		{
			var wav = SoundFile.Load( $"mount://sote/sounds/{file}.vsnd" );
			if ( wav != null && wav.IsValid )
				effects[index] = new SoundEvent { Sounds = [wav], Distance = 100 * PcMeshes.Scale,
					MinDistance = 10 * PcMeshes.Scale, DistanceAttenuation = true, UI = index == (int)Cue.Latch,
					ReverbEnabled = index != (int)Cue.ImpactSound };
			index++;
		}
		foreach ( var file in new[] { "probfir3", "wamproar", "gardroar", "door", "latch1", "ex-tiny1", "ex-lrg1", "wlkbst03", "atst_2", "ex-med1" } )
			LoadCue( file );
		if ( Networking.IsHost && Level is 14 or 15 or 20 or 21 or 22 )
		{
			LoadCue( "droiddn2" );
			LoadCue( "probe-1" );
		}
		if ( Networking.IsHost && Level is 4 or 5 or 14 or 15 or 20 or 21 or 22 or 25 or 26 or 27 )
		{
			if ( Level is 4 or 5 ) Music( "04" );
			Actors.AddRange( Scene.GetAllComponents<EchoCombat>().Where( x => !x.Standalone && x.Encounter == this ).OrderBy( x => x.ActorIndex ) );
			if ( Level is 5 or 15 )
				Walker = Scene.GetAllComponents<EchoWalker>().FirstOrDefault( w => !w.Standalone && w.Encounter == this );
			if ( Level == 15 )
				foreach ( var boss in Scene.GetAllComponents<GallBoss>() )
				{
					if ( boss.Standalone || boss.Encounter != this ) continue;
					if ( boss.Ship ) Slave = boss;
					else Fett = boss;
				}
		}

	}

	// 4A0AB5..4A0BF5. Only class zero calls to nearby troops and
	// checks a separate four-unit-high line to Humn for the voice.
	internal void TroopAlert( EchoCombat actor, Component target )
	{
		if ( actor.Beast || actor.DroidKind != 0 || ImperialTargets.IgnorePlayers ||
			!target.IsValid() || target.GetComponent<PlayerController>() is not {} player || !Living( player ) ) return;
		var height = Vector3.Up * (4 * PcMeshes.Scale);
		if ( !EchoPursuit.Clear( actor, actor.WorldPosition + height, player, player.WorldPosition + height ) ) return;
		NpcFx.SoundAt( actor, Game.Random.Int( 76, 81 ), actor.WorldPosition, Game.Random.Float( .9f, 1.1f ), 32000 );
	}

	// PC random distribution. Other systems in the original consume values
	// from the same stream, so individual rolls won't stay in sync.
	internal float Roll()
	{
		randomState = unchecked( randomState * 1103515245 + 12345 );
		return MathF.Abs( (float)randomState ) / 2147483648f;
	}

	internal void Noise( Vector3 from, float radiusSquared, bool sandboxOnly = false )
	{
		foreach ( var actor in Actors )
			if ( actor.IsValid() && (actor.Standalone || !sandboxOnly && CombatPlayer.IsValid()) &&
				NpcRules.Heard( actor.DroidKind is 3 or 4,
				(actor.WorldPosition - from).LengthSquared / 144, radiusSquared ) )
				actor.Hear();
	}

	internal static void Gravity( Component actor, bool standalone, ref float fallSpeed, float dt )
	{
		const float scale = PcMeshes.Scale;
		var ray = actor.Scene.Trace.Ray( actor.WorldPosition + Vector3.Up * 10,
			actor.WorldPosition - Vector3.Up * Math.Max( 16, (fallSpeed + 30 * dt) * dt * scale + 1 ) )
			.IgnoreGameObjectHierarchy( actor.GameObject );
		var floor = (standalone ? ray.WithoutTags( "player", "npc", "trigger" ) : ray.WithTag( "world" )).Run();
		float gap = floor.Hit ? (actor.WorldPosition.z - floor.EndPosition.z) / scale : float.PositiveInfinity;
		if ( gap > 0.02f )
		{
			fallSpeed += 30 * dt;
			float step = fallSpeed * dt;
			actor.WorldPosition -= Vector3.Up * (Math.Min( step, gap ) * scale);
			if ( step < gap ) return;
		}
		else if ( gap < 0 ) actor.WorldPosition += Vector3.Up * (Math.Min( -gap, 40 * dt ) * scale);
		fallSpeed = 0;
		// Mounted actors use a point trace instead of BaseNpc ground movement.
		if ( floor.Hit && floor.GameObject.IsValid() && floor.GameObject.GetComponent<PitFloor>().IsValid() )
		{
			if ( actor is EchoCombat troop && troop.Health > 0 ) troop.Health = 0;
			else if ( actor is EchoWalker walker ) walker.BeginDeath();
		}
	}

	void Rank()
	{
		if ( Actors.Count == 0 ) return;
		var origin = Player.WorldPosition;
		int count = 0;
		for ( int i = 0; i < Actors.Count; i++ )
		{
			var a = Actors[i];
			if ( !a.IsValid() ) continue;
			a.Near = false;
			// 4A3ED9 skips states 6/7, not the state 5 death animation.
			// Map actors are removed at its end. Menu actors rank only while alive.
			if ( a.Standalone && a.Health <= 0 ) continue;
			float distance = (a.WorldPosition - origin).LengthSquared;
			if ( !float.IsFinite( distance ) ) continue;
			if ( count == nearest.Length && distance >= nearest[count - 1].Distance ) continue;
			if ( count < nearest.Length ) count++;
			int slot = count - 1;
			while ( slot > 0 && distance < nearest[slot - 1].Distance )
			{
				nearest[slot] = nearest[slot - 1];
				slot--;
			}
			nearest[slot] = (distance, i);
		}
		for ( int i = 0; i < count; i++ ) Actors[nearest[i].Index].Near = true;
	}

	internal static float JediDamage( float raw, float unit ) =>
		Math.Max( 1, (float)(raw * 5 * (0.7 + 0.3 * unit)) );

	internal void Impact( GameObject attacker, GameObject target, Vector3 origin, Vector3 point, float raw, bool presented = false, bool seeker = false )
	{
		if ( !Networking.IsHost || !target.IsValid() || target.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim ) return;
		if ( target.GetComponentInParent<PlayerController>().IsValid() && !(attacker.IsValid() && attacker.GetComponent<PlayerController>().IsValid()) ) raw =
			attacker.IsValid() && attacker.GetComponent<TrainEnemy>().IsValid() ? raw * (.7f + .3f * Roll()) :
			attacker.IsValid() && (attacker.GetComponent<EchoWalker>().IsValid() || attacker.GetComponent<GallBoss>().IsValid() || attacker.GetComponent<GallPatrol>().IsValid())
			? Math.Max( 1, (float)(raw * 1.5 * (0.7 + 0.3 * Roll())) ) : JediDamage( raw, Roll() );
		var hit = new DamageInfo( raw, attacker.IsValid() ? attacker : null, null ) { Origin = origin, Position = point };
		if ( presented ) hit.Tags.Add( "sote_effect" );
		if ( seeker ) hit.Tags.Add( ArmorSource.Seeker );
		victim.OnDamage( hit );
	}

	internal void Fire( GameObject owner, Vector3 origin, Vector3 direction, float speed = 200, float damage = 10,
		float length = 1, float life = 5, ShotKind kind = ShotKind.Bolt )
	{
		LaunchBolt( owner, origin, direction, speed, damage, length, life, kind, kind == ShotKind.Blaster ? LaunchSpeed( owner ) : 0 );
	}

	internal void LaunchBolt( GameObject owner, Vector3 origin, Vector3 direction, float speed, float damage,
		float length, float life, ShotKind kind, float forward )
	{
		if ( MenuHunters > 0 && Networking.IsHost && owner.IsValid() && !ImperialTargets.IgnoredSource( owner ) &&
			owner.GetComponentInParent<IDamageable>() is Component shooter )
			foreach ( var hunter in Scene.GetAllComponents<JunkHunter>() ) hunter.HearShot( shooter, origin );
		ref var shot = ref pool[cursor];
		cursor = (cursor + 1) % pool.Length;
		shot.Owner = owner;
		shot.Position = origin;
		shot.Direction = direction;
		shot.Speed = speed;
		shot.ForwardSpeed = forward;
		shot.Damage = damage;
		shot.Life = life;
		shot.Kind = kind;
		shot.Contracting = false;
		shot.Initial = kind != ShotKind.Bolt;
		shot.Trail = shot.Initial ? length * PcMeshes.Scale : 0;
		if ( !shot.Visual.IsValid() )
		{
			shot.Visual = new GameObject( false, "Echo blaster" ) { Parent = GameObject };
			shot.Visual.AddComponent<ModelRenderer>().Model = Bolt;
		}
		shot.Visual.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( -90 );
		if ( kind == ShotKind.Blaster )
		{
			// Resolve the first 30 PC units before drawing, so nearby cover clips the beam.
			StepShot( ref shot, 0 );
			return;
		}
		shot.Visual.WorldPosition = origin;
		shot.Visual.WorldScale = BoltScale( length );
		shot.Visual.Enabled = true;
	}

	[Property] public GameObject PanelWorld { get; set; }

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Controls == null || !PanelWorld.IsValid() || !Input.Pressed( "Use" ) ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || !Living( player ) ) continue;
			if ( Networking.IsHost ) { UseControl( player ); continue; }
			// The map is local. Only its current motion owner has a shared ID.
			foreach ( var motion in Scene.GetAllComponents<CampaignMotion>() )
				if ( motion.Presents( this ) ) { RequestControl( motion.Id, player.Id ); break; }
		}
	}

	[Rpc.Host( NetFlags.Reliable )]
	static void RequestControl( Guid owner, Guid playerId )
	{
		var scene = Game.ActiveScene;
		if ( Rpc.Caller is not { IsActive: true } ||
			scene?.Directory.FindComponentByGuid( owner ) is not CampaignMotion motion ||
			!motion.IsValid() || !motion.Active ||
			scene.Directory.FindComponentByGuid( playerId ) is not PlayerController player ||
			!player.IsValid() || !player.IsProxy || player.Network.Owner != Rpc.Caller ) return;
		foreach ( var encounter in scene.GetAllComponents<EchoEncounter>() )
			if ( encounter.Motion == motion ) { encounter.UseControl( player ); break; }
	}

	void UseControl( PlayerController player )
	{
		if ( !Networking.IsHost || !Living( player ) || !player.EnablePressing || !PanelWorld.IsValid() ||
			player.GetComponentInParent<BaseChair>().IsValid() ) return;
		// Native IPressable dispatch is local. For a remote player resolve the
		// first hit on the host, using the controller's scaled interaction reach.
		if ( player.IsProxy && Level is 4 or 5 )
		{
			var reach = player.ReachLength * MathF.Abs( player.WorldTransform.UniformScale );
			var hit = Scene.Trace.Ray( player.EyePosition, player.EyePosition + player.EyeAngles.ToRotation().Forward * reach )
				.IgnoreGameObjectHierarchy( player.GameObject ).HitTriggers().Run();
			if ( hit.Hit && !hit.StartedSolid && hit.GameObject?.GetComponent<EchoControl>() is {} control &&
				control.Encounter == this && control.Source is { Panel: null } )
			{
				control.Activate();
				return;
			}
		}
		if ( !player.GroundObject.IsValid() || player.GroundObject.Parent != PanelWorld ||
			player.GroundObject.GetComponent<EchoFloor>() is not {} floor ) return;

		// 44AACB, 44AE11. The player origin is temporarily raised by
		// 4.3 - 10 * stance. Map Sandbox ducking to the PC stance endpoints.
		float height = player.IsDucking ? 2.3f : 4.3f;
		var start = player.WorldPosition + Vector3.Up * (height * PcMeshes.Scale);
		var forward = player.EyeAngles.ToRotation().Forward;
		var panel = FindPanel( player, floor.Region, start, start, forward );
		// Approved Sandbox crosshair alignment. The target must still be
		// within the original PC reach, even when aiming down from above.
		if ( panel == null ) panel = FindPanel( player, floor.Region, start, player.EyePosition, forward );
		panel?.Activate();
	}

	EchoControl FindPanel( PlayerController player, int region, Vector3 origin, Vector3 from, Vector3 forward )
	{
		const float reach = 5 * PcMeshes.Scale;
		var end = from + forward * (reach + (from - origin).Length);
		var ray = Scene.Trace.Ray( from, end ).IgnoreGameObjectHierarchy( player.GameObject );
		var first = ray.Run();
		if ( !first.Hit || first.StartedSolid ) return null;
		// 49E380 searches linked interaction surfaces and moving objects.
		// Preserve every other Sandbox blocker, including children of the world.
		var hit = first.GameObject == PanelWorld ? ray.IgnoreGameObject( PanelWorld ).Run() : first;
		if ( !hit.Hit || hit.StartedSolid || hit.Distance <= 0 || (hit.HitPosition - origin).Length > reach ||
			hit.GameObject?.GetComponent<EchoControl>() is not {} panel || panel.Encounter != this ||
			panel.Source?.Panel is not {} surface || Array.IndexOf( surface.Floors, region ) < 0 ) return null;
		if ( first.GameObject == PanelWorld && first.Distance + .001f < hit.Distance &&
			(surface.Housing is not {} face || !OnHousing( face, first )) ) return null;
		return panel;
	}

	static bool OnHousing( LevelData.Face face, SceneTraceResult hit )
	{
		// These six vertical rectangles have opposite corners A and C.
		// Check the finite segment and plane, independent of cooked triangle order.
		var a = face.A * PcMeshes.Scale;
		var c = face.C * PcMeshes.Scale;
		var edge = (c - a).WithZ( 0 );
		var p = hit.HitPosition;
		float along = Vector3.Dot( p - a, edge.Normal );
		return along >= 0 && along <= edge.Length && p.z >= Math.Min( a.z, c.z ) && p.z <= Math.Max( a.z, c.z )
			&& MathF.Abs( Vector3.Dot( hit.Normal, edge.Normal ) ) < .001f
			&& MathF.Abs( Vector3.Dot( p - a, Vector3.Cross( edge.Normal, Vector3.Up ) ) ) < .001f;
	}
	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor ) return;
		bool liveSpecial = StepSpecials();
		if ( Level == 0 && OrdUsers == 0 && !liveSpecial && Weapons == 0 && MenuGuns == 0 && MenuWalkers == 0 && MenuBosses == 0 && Actors.Count == 0 && !pool.Any( s => s.Life > 0 ) && !flashes.Any( f => f.TimeLeft > 0 ) )
		{
			GameObject.Destroy();
			return;
		}
		if ( !Networking.IsHost )
		{
			StepVisuals();
			return;
		}
		if ( departing ) AdvanceDeparture( Time.Delta );
		if ( !Player.IsValid() )
		{
			floorRegion = -1;
			Player = Scene.GetAllComponents<PlayerController>().FirstOrDefault();
			aimFar = DefaultFar;
			playerProfile = Player.IsValid() ? (Level >= 20 ? FootLevel.For( Level )?.Profiles : EchoBase.Fog( Level, Campaign ))?.NewView() : null;
		}
		if ( Level is 4 or 5 or 14 or 15 or 25 or 26 or 27 or 20 or 21 or 22 ) UpdateCombatPlayer();
		if ( Level is 26 or 27 && Player.IsValid() && GetComponentInParent<SewerScripts>() is { PlayerRegion: >= 0 } palace &&
			playerProfile?.Advance( palace.PlayerRegion, Player.EyePosition.z / PcMeshes.Scale, Time.Delta ) is { Enabled: true } fog )
			aimFar = fog.Far;
		if ( Level == 25 && Player.IsValid() && Water is {} water && water.TryView( Player, out _, out var wetFog ) && wetFog.Enabled )
			aimFar = wetFog.Far;
		if ( Player.IsValid() && Controls != null ) StepScripts();
		else if ( scriptSound != null ) StopScriptSound();
		if ( Player.IsValid() ) Rank();
		HumanProvoked -= Time.Delta;
		TrooperProvoked -= Time.Delta;
		StepVisuals();
	}

	void StepVisuals()
	{
		for ( int i = 0; i < flashes.Length; ++i )
		{
			ref var fx = ref flashes[i];
			if ( fx.TimeLeft <= 0 ) continue;
			fx.Tick( FlashFrames( fx.Family ), Time.Delta );
		}
		for ( int i = 0; i < pool.Length; i++ )
		{
			ref var shot = ref pool[i];
			if ( shot.Life > 0 ) StepShot( ref shot, Time.Delta );
		}
	}

	void StepShot( ref Shot shot, float dt )
	{
		// 401A4F tests the full initial segment without consuming flight time.
		bool first = shot.Initial;
		shot.Initial = false;
		if ( !first ) shot.Life -= dt;
		bool beam = shot.Kind == ShotKind.Blaster;
		float step = first ? shot.Trail : (shot.Speed * PcMeshes.Scale + shot.ForwardSpeed) * dt;
		if ( beam && shot.Life < 0 )
		{
			shot.Release();
			return;
		}
		if ( shot.Contracting )
		{
			// 401AAD–401BAF advances the tail twice per update against a fixed tip.
			shot.Trail -= 2 * step;
			if ( shot.Trail <= 0 || shot.Life <= 0 ) shot.Release();
			else shot.DrawBeam();
			return;
		}

		var start = shot.Position;
		var end = start + shot.Direction * step;
		var ray = Scene.Trace.Ray( start, end ).UseHitboxes();
		if ( shot.Owner.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( shot.Owner );
		var trace = ray.Run();
		if ( trace.Hit )
		{
			var owner = shot.Owner;
			float damage = shot.Damage;
			shot.Owner = null;
			// 401A76 / 401C56 clip the segment to the hit without moving the tail back.
			if ( beam ) shot.Trail = (shot.Trail - step) + (trace.EndPosition - start).Length;
			if ( beam && shot.Trail > 0 && shot.Life > 0 )
			{
				shot.Position = trace.EndPosition;
				shot.ForwardSpeed = 0;
				shot.Contracting = true;
				shot.DrawBeam();
				// Snap to the contact before interpolating the shortening tail.
				shot.Visual.Transform.ClearInterpolation();
			}
			else shot.Release();
			if ( beam ) BlasterImpact( trace.GameObject, trace.EndPosition, trace.Normal, trace.Surface );
			else SurfaceImpact( trace.EndPosition, trace.Normal, trace.Surface );
			Impact( owner, trace.GameObject, start, trace.EndPosition, damage, true );
			return;
		}
		if ( shot.Life <= 0 )
		{
			shot.Release();
			return;
		}
		shot.Position = end;
		if ( beam && first )
		{
			shot.DrawBeam();
			shot.Visual.Transform.ClearInterpolation();
		}
		else shot.Visual.WorldPosition = end - shot.Direction * shot.Trail;
	}

	protected override void OnDestroy()
	{
		entries?.Clear();
		StopDeparture();
		Falcon = PanelWorld = null;
		ClearSpecials();
		music?.Stop();
		music = null;
		if ( Networking.IsHost && Motion.IsValid() ) Motion.GameObject.Destroy();
		Motion = null;
		Controls = null;
		playerProfile = null;
		StopScriptSound();
		Actors.Clear();
		Walker = null;
		Fett = Slave = null;
		Impacts = null;
		Bolt = null;
		Player = null;
		CombatPlayer = null;
		Array.Clear( pool );
		Array.Clear( effects );
		Array.Clear( flashes );
	}
}
