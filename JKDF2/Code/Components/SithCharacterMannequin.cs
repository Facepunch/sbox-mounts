using System;

namespace SithEngine;

[Title( "Sith Character Mannequin" )]
[Category( "Sith Engine" )]
[Icon( "accessibility_new" )]
[Library( "sith_character_mannequin" )]
public sealed class SithCharacterMannequin : Component, Component.IPressable
{
	[Property] public string CharacterId { get; set; }
	[Property] public string DisplayName { get; set; }
	[Property] public string Model3do { get; set; }
	[Property] public string ModelUrl { get; set; }
	[Property] public string SoundClass { get; set; }
	[Property] public SithSaberColor DefaultSaberColor { get; set; } = SithSaberColor.Green;
	[Property, Sync, ClientEditable, Title( "Drop Death Backpack" ), Group( "Character" )]
	public bool DropDeathBackpack { get; set; } = true;
	[Property] public GameObject VisualObject { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public Collider Collider { get; set; }

	[Sync( SyncFlags.FromHost )] public PlayerController Possessor { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool IsPossessorDead { get; private set; }
	[Sync] public string SyncedClip { get; set; } = "stand";
	[Sync] public bool SyncedClipLoop { get; set; } = true;
	[Sync] public float SyncedClipRate { get; set; } = 1f;
	[Sync] public int SyncedClipSerial { get; set; }
	[Sync] public bool SyncedHideRightHand { get; set; }
	[Sync] public float SyncedBodyYaw { get; set; }
	[Sync] public float SyncedVisualLocalZ { get; set; } = 46.84f;
	[Sync] public string SyncedUpperClip { get; set; }
	[Sync] public int SyncedUpperSerial { get; set; }
	[Sync] public bool SyncedUpperHold { get; set; }
	[Sync] public float SyncedAimPitch { get; set; }

	internal SithMount ContentMount => Sandbox.Mounting.Directory.Get( "jkdf2" ) as SithMount;

	internal float FeetOffsetZ =>
		(Renderer.IsValid() && Renderer.Model is { IsError: false } m ? m.Bounds.Mins.z : -46.84f)
		+ (VisualObject.IsValid() ? VisualObject.LocalPosition.z : 0f);

	private PlayerController _boundPlayer;
	private SithCharacter _boundCharacter;
	private bool _lastKnownPossessorValid;
	private Vector3 _lastPos;
	private float _lastYaw;

	private string _idleClip = "stand";
	private TimeUntil _nextFidget = 5f;
	private TimeUntil _fidgetEnd;
	private bool _playingFidget;

	protected override async Task OnLoad()
	{
		await base.OnLoad();

		await Sandbox.Mounting.Directory.Mount( "jkdf2" );
		if ( !IsValid )
			return;

		EnsureRendererModel();
	}

	protected override void OnStart()
	{
		EnsureRendererModel();

		if ( Renderer.IsValid() )
		{
			Renderer.UseAnimGraph = false;
			PlayIdleSequence( "stand", loop: true );
		}

		_nextFidget = Game.Random.Float( 6f, 12f );
		SyncBinding();
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost )
		{
			if ( Possessor.IsValid() && !Possessor.GameObject.IsDestroyed )
			{
				_lastKnownPossessorValid = true;
				_lastPos = Possessor.WorldPosition;
				_lastYaw = Possessor.EyeAngles.yaw;
			}
			else if ( _lastKnownPossessorValid )
			{
				ReleasePossessorOnHost( _lastPos, _lastYaw );
			}
		}

		SyncBinding();

		if ( !Possessor.IsValid() )
			UpdateUnpossessedIdle();
	}

	protected override void OnDestroy()
	{
		DetachBoundCharacter();
		_boundPlayer = null;
		base.OnDestroy();
	}

	public bool CanPress( IPressable.Event e )
	{
		return !Possessor.IsValid() && e.Source is PlayerController pc && pc.IsValid() && !pc.GameObject.IsDestroyed;
	}

	public IPressable.Tooltip? GetTooltip( IPressable.Event e )
	{
		if ( Possessor.IsValid() )
			return null;

		return new IPressable.Tooltip(
			$"Possess {DisplayName}",
			"accessibility_new",
			"B: 1st/3rd Person  •  Hold E: Exit" );
	}

	public bool Press( IPressable.Event e )
	{
		if ( e.Source is not PlayerController pc || !pc.IsValid() || pc.GameObject.IsDestroyed )
			return false;

		RequestPossess( pc );
		return true;
	}

	[Rpc.Host]
	public void RequestPossess( PlayerController player )
	{
		if ( !player.IsValid() || player.GameObject.IsDestroyed || player.Network.Owner != Rpc.Caller || Possessor.IsValid() )
			return;

		// Release any other mannequin this player is currently possessing before switching.
		foreach ( var other in Scene.GetAllComponents<SithCharacterMannequin>() )
		{
			if ( other != this && other.IsValid() && other.Possessor == player )
				other.ReleasePossessorOnHost( player.WorldPosition, player.EyeAngles.yaw );
		}

		var spawnPos = WorldPosition + Vector3.Up * FeetOffsetZ;
		var spawnYaw = WorldRotation.Yaw();

		Possessor = player;
		IsPossessorDead = false;
		SyncedBodyYaw = spawnYaw;
		SyncedClip = "stand";
		SyncedClipLoop = true;
		SyncedClipRate = 1f;
		SyncedHideRightHand = false;
		SyncedUpperClip = null;
		SyncedUpperHold = false;

		_lastKnownPossessorValid = true;
		_lastPos = spawnPos;
		_lastYaw = spawnYaw;

		if ( player.Network.Owner is { } owner )
		{
			Network.AssignOwnership( owner );
			using ( Rpc.FilterInclude( owner ) )
			{
				TeleportPossessor( player, spawnPos, spawnYaw );
			}
		}
		else
		{
			TeleportPossessor( player, spawnPos, spawnYaw );
		}
	}

	[Rpc.Host]
	public void RequestUnpossess( Vector3 dropPos, float dropYaw )
	{
		if ( !Possessor.IsValid() || Possessor.Network.Owner != Rpc.Caller )
			return;

		if ( !dropPos.IsFinite || !float.IsFinite( dropYaw ) )
			return;

		ReleasePossessorOnHost( dropPos, dropYaw );
	}

	internal void ReleasePossessorOnHost( Vector3 dropFeetPos, float dropYaw )
	{
		if ( !Networking.IsHost )
			return;

		WorldPosition = dropFeetPos - Vector3.Up * FeetOffsetZ;
		WorldRotation = Rotation.FromYaw( dropYaw );
		Transform.ClearInterpolation();

		Possessor = null;
		IsPossessorDead = false;
		SyncedClip = "stand";
		SyncedClipLoop = true;
		SyncedClipRate = 1f;
		SyncedHideRightHand = false;
		SyncedBodyYaw = dropYaw;
		SyncedUpperClip = null;
		SyncedUpperHold = false;
		_lastKnownPossessorValid = false;

		Network.DropOwnership();
	}

	internal void EnterPossessorDeathOnHost( bool isBlast, bool isDrown = false )
	{
		if ( !Networking.IsHost || !Possessor.IsValid() || IsPossessorDead )
			return;

		IsPossessorDead = true;
		var inv = Possessor.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );
		if ( DropDeathBackpack && inv.IsValid() )
			SpawnDeathBackpackOnHost( Possessor, inv );

		inv?.ForceHolster();
		BroadcastDeathFeedback( isBlast, isDrown );
	}

	private void SpawnDeathBackpackOnHost( PlayerController deadPlayer, BaseInventoryComponent inv )
	{
		var mount = ContentMount;
		if ( mount is null || Scene is null )
			return;

		var bpGo = new GameObject( true, "Death Backpack" )
		{
			WorldPosition = deadPlayer.WorldPosition + Vector3.Up * 20f,
			WorldRotation = Rotation.FromYaw( deadPlayer.EyeAngles.yaw ),
			NetworkMode = NetworkMode.Object
		};
		bpGo.Tags.Add( "prop", "removable", "noclip" );

		var bp = bpGo.AddComponent<SithDeathBackpack>();
		bp.PopulateFromInventory( inv );
		if ( !bp.HasContents )
		{
			bpGo.Destroy();
			return;
		}

		var modelUrl = mount.FindModelUrl( "bpck.3do" );
		var model = !string.IsNullOrWhiteSpace( modelUrl ) ? Model.Load( modelUrl ) : null;
		if ( model is not null && !model.IsError )
		{
			bpGo.AddComponent<ModelRenderer>().Model = model;
			var col = bpGo.AddComponent<BoxCollider>();
			col.Scale = model.Bounds.Size;
			col.Center = model.Bounds.Center;
		}
		else
		{
			var col = bpGo.AddComponent<BoxCollider>();
			col.Scale = new Vector3( 16f, 16f, 16f );
		}

		var rb = bpGo.AddComponent<Rigidbody>();
		rb.MotionEnabled = false;

		bpGo.AddComponent<SithMagsealProp>();

		var motion = bpGo.AddComponent<SithPickupMotion>();
		motion.Mode = SithPickupMode.JkPickup;
		motion.FloorClearance = 14.5f;
		motion.LaunchDropArc( Vector3.Up * 110f + Vector3.Random.WithZ( 0f ) * 40f );

		var cleanup = bpGo.AddComponent<SithTemporaryCleanup>();
		cleanup.Lifetime = 30f;

		bpGo.NetworkSpawn( true, null );
	}

	[Rpc.Host]
	public void RequestRespawnFromDeath()
	{
		if ( !Possessor.IsValid() || Possessor.GameObject.IsDestroyed || Possessor.Network.Owner != Rpc.Caller || !IsPossessorDead )
			return;

		var player = Possessor;
		var owner = player.Network.Owner;
		var dropPos = player.WorldPosition;
		var dropYaw = SyncedBodyYaw;

		ReleasePossessorOnHost( dropPos, dropYaw );
		SyncBinding();
		_ = RespawnPlayerOnHostAsync( player, owner );
	}

	private async Task RespawnPlayerOnHostAsync( PlayerController player, Connection owner )
	{
		var scene = Scene;
		if ( owner is not null && scene.IsValid() )
		{
			foreach ( var sys in scene.GetAll<Component.INetworkListener>() )
			{
				if ( sys is null || !string.Equals( sys.GetType().Name, "GameManager", StringComparison.Ordinal ) )
					continue;

				var respawnMethod = Game.TypeLibrary.GetType( sys.GetType() )?.GetMethod( "Respawn" );
				if ( respawnMethod is not null )
				{
					if ( player.IsValid() && !player.GameObject.IsDestroyed )
						player.GameObject.Destroy();

					await Task.Delay( 50 );
					if ( !Networking.IsHost || !scene.IsValid() )
						return;

					respawnMethod.Invoke( sys, [owner] );
					return;
				}
			}
		}

		if ( !player.IsValid() || player.GameObject.IsDestroyed )
			return;

		var spawnPoints = Scene.GetAllComponents<SpawnPoint>().Where( x => x.IsValid() ).ToList();
		if ( spawnPoints.Count > 0 )
		{
			var chosen = spawnPoints[Game.Random.Int( 0, spawnPoints.Count - 1 )];
			player.WorldPosition = chosen.WorldPosition;
			player.EyeAngles = new Angles( 0f, chosen.WorldRotation.Yaw(), 0f );
			if ( player.Body.IsValid() )
				player.Body.Velocity = Vector3.Zero;
			player.Transform.ClearInterpolation();
		}

		foreach ( var dmg in player.Components.GetAll<IDamageable>( FindMode.EverythingInSelf ) )
		{
			if ( dmg is not Component comp || !comp.IsValid() || dmg.MaxHealth <= 0f )
				continue;

			var dmgType = Game.TypeLibrary.GetType( comp.GetType() );
			if ( dmgType?.GetProperty( "Health" ) is { CanWrite: true } hpProp )
				hpProp.SetValue( comp, dmg.MaxHealth );
			break;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void TeleportPossessor( PlayerController player, Vector3 pos, float yaw )
	{
		if ( !player.IsValid() || player.IsProxy )
			return;

		player.WorldPosition = pos;
		player.EyeAngles = new Angles( 0f, yaw, 0f );
		if ( player.Body.IsValid() )
			player.Body.Velocity = Vector3.Zero;
		player.Transform.ClearInterpolation();
	}

	[Rpc.Broadcast]
	internal void BroadcastCharacterSound( string eventName, float volume )
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( Possessor.IsValid() && !Possessor.IsProxy )
			return;

		_boundCharacter?.PlayRemoteSoundEvent( eventName, volume );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void BroadcastHurtFeedback( bool isEnergy, bool isFire, bool isDrown = false )
	{
		_boundCharacter?.OnHurtFeedback( isEnergy, isFire, isDrown );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void BroadcastDeathFeedback( bool isBlast, bool isDrown = false )
	{
		_boundCharacter?.OnDeathFeedback( isBlast, isDrown );
	}

	internal Model EnsureModelLoaded()
	{
		EnsureRendererModel();
		if ( Renderer.IsValid() && Renderer.Model.IsValid() && !Renderer.Model.IsError )
			return Renderer.Model;

		var url = !string.IsNullOrWhiteSpace( ModelUrl )
			? ModelUrl
			: ContentMount?.FindModelUrl( Model3do );
		if ( string.IsNullOrWhiteSpace( url ) )
			return null;

		var model = Model.Load( url );
		return model is { IsError: false } ? model : null;
	}

	private void EnsureRendererModel()
	{
		if ( !Renderer.IsValid() )
			return;

		if ( Renderer.Model.IsValid() && !Renderer.Model.IsError )
			return;

		var url = !string.IsNullOrWhiteSpace( ModelUrl )
			? ModelUrl
			: ContentMount?.FindModelUrl( Model3do );
		if ( string.IsNullOrWhiteSpace( url ) )
			return;

		var model = Model.Load( url );
		if ( model is { IsError: false } )
		{
			Renderer.Model = model;
		}
	}

	private void SyncBinding()
	{
		var target = Possessor.IsValid() && !Possessor.GameObject.IsDestroyed ? Possessor : null;
		if ( target == _boundPlayer )
			return;

		DetachBoundCharacter();
		_boundPlayer = target;

		bool occupied = target.IsValid();
		if ( VisualObject.IsValid() )
			VisualObject.Enabled = !occupied;
		if ( Collider.IsValid() )
			Collider.Enabled = !occupied;

		if ( !occupied )
		{
			_playingFidget = false;
			_nextFidget = Game.Random.Float( 5f, 10f );
			PlayIdleSequence( "stand", loop: true );
			return;
		}

		// Clean up any leftover character attachment on the target player before attaching ours.
		foreach ( var existing in target.GameObject.Components.GetAll<SithCharacter>( FindMode.EverythingInSelf ) )
		{
			if ( existing.IsValid() )
				existing.DetachAndDestroy();
		}

		var ch = target.GameObject.AddComponent<SithCharacter>();
		ch.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		ch.Initialize( this, target );
		_boundCharacter = ch;
	}

	private void DetachBoundCharacter()
	{
		if ( _boundCharacter.IsValid() )
			_boundCharacter.DetachAndDestroy();
		_boundCharacter = null;

		if ( VisualObject.IsValid() )
			VisualObject.Enabled = true;
		if ( Collider.IsValid() )
			Collider.Enabled = true;
	}

	private void UpdateUnpossessedIdle()
	{
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() )
			return;

		if ( _playingFidget )
		{
			if ( _fidgetEnd )
			{
				_playingFidget = false;
				_nextFidget = Game.Random.Float( 7f, 14f );
				PlayIdleSequence( "stand", loop: true );
			}
			return;
		}

		if ( _nextFidget )
		{
			var fidgetClip = Game.Random.Int( 0, 1 ) == 0 ? "fidget" : "fidget2";
			if ( PlayIdleSequence( fidgetClip, loop: false, out float dur ) )
			{
				_playingFidget = true;
				_fidgetEnd = dur;
			}
			else
			{
				_nextFidget = Game.Random.Float( 7f, 14f );
			}
		}
	}

	private bool PlayIdleSequence( string clipName, bool loop ) => PlayIdleSequence( clipName, loop, out _ );

	private bool PlayIdleSequence( string clipName, bool loop, out float duration )
	{
		duration = 1f;
		if ( !Renderer.IsValid() || !Renderer.Enabled || Renderer.Model is null )
			return false;

		if ( _idleClip.Equals( clipName, StringComparison.OrdinalIgnoreCase ) && loop )
			return true;

		foreach ( var name in Renderer.Model.AnimationNames )
		{
			if ( !name.Equals( clipName, StringComparison.OrdinalIgnoreCase ) )
				continue;

			Renderer.UseAnimGraph = false;
			Renderer.Sequence.Name = name;
			Renderer.Sequence.Time = 0f;
			Renderer.Sequence.Looping = loop;
			Renderer.Sequence.Blending = true;
			Renderer.PlaybackRate = 1f;
			duration = Renderer.Sequence.Duration > 0.05f ? Renderer.Sequence.Duration : 1f;
			_idleClip = name;
			return true;
		}

		return false;
	}
}
