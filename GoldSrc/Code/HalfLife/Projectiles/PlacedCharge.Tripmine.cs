using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed partial class PlacedCharge
{
	TimeUntil _arm, _nextCheck;
	TimeUntil? _detonateAt;
	float _mineHealth = 1;
	bool _disarmed;

	[Sync( SyncFlags.FromHost ), Change( nameof( RefreshMineCollider ) )] float BeamFraction { get; set; } = -1;
	bool Armed => BeamFraction >= 0;
	LineRenderer _beam;
	GameObject _support;
	Transform _supportPose;
	SoundHandle _chargeSound;

	internal static void Attach( PlayerController player, SceneTraceResult hit )
	{
		var go = new GameObject( false, "Laser tripmine" );
		go.WorldPosition = hit.EndPosition + hit.Normal * 8;
		go.WorldRotation = Rotation.LookAt( hit.Normal );
		var charge = AddMine( go );
		charge.Thrower = player.GameObject;
		charge.SetSupport( hit.GameObject );
		go.Enabled = true;
		go.NetworkSpawn( true, null );
		charge.PlayMineSound( false );
	}

	internal static MapEntity CreateMapMine( Entity entity )
	{
		var point = MapBuilder.CreatePoint( entity );
		point.NetworkMode = NetworkMode.Object;
		var angles = entity.Angles;
		point.WorldRotation = Rotation.From( -angles.pitch, angles.yaw, angles.roll );
		var mine = AddMine( point );
		mine.FastPowerUp = (entity.SpawnFlags & 1) != 0;
		return point.AddComponent<Relay>();
	}

	[Property] public bool FastPowerUp { get; set; }

	static PlacedCharge AddMine( GameObject go )
	{
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "mount://hl1/valve/models/v_tripmine.mdl.vmdl" );
		PoseMine( renderer, "world" );
		var collider = go.AddComponent<BoxCollider>();
		collider.Scale = Vector3.One * 16;
		collider.IsTrigger = true;
		var charge = go.AddComponent<PlacedCharge>();
		charge.IsMine = true;
		return charge;
	}

	protected override void OnStart()
	{
		if ( !IsMine || !Networking.IsHost ) return;
		_arm = FastPowerUp ? 1f : 2.5f;
		_nextCheck = 0.2f;
	}

	void SetSupport( GameObject support )
	{
		_support = support;
		if ( support.IsValid() ) _supportPose = support.WorldTransform;
	}

	protected override void OnStart()
	{
		if ( IsMine ) RefreshMineCollider( BeamFraction, BeamFraction );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayMineSound( bool armed )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount ) return;
		_chargeSound?.Stop();
		var audio = mount.NpcAudio;
		if ( armed ) NpcAudio.Play( audio.Find( "weapons/mine_activate.wav" ), WorldPosition, 0.5f, 0.75f );
		else
		{
			NpcAudio.Play( audio.Find( "weapons/mine_deploy.wav" ), WorldPosition );
			_chargeSound = NpcAudio.Play( audio.Find( "weapons/mine_charge.wav" ), WorldPosition, 0.2f );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void StopChargeSound() => _chargeSound?.Stop();

	protected override void OnDisabled() => _chargeSound?.Stop();

	internal static void PoseMine( SkinnedModelRenderer renderer, string pose )
	{
		var body = 3;
		foreach ( var part in renderer.Model.Parts.All )
		{
			if ( part.Choices.Count == 0 ) continue;
			renderer.SetBodyGroup( part.Name, body % part.Choices.Count );
			body /= part.Choices.Count;
		}
		renderer.UseAnimGraph = false;
		renderer.Sequence.Name = pose;
	}

	void RefreshMineCollider( float before, float after )
	{
		if ( GetComponent<BoxCollider>() is { } collider ) collider.IsTrigger = after < 0;
	}

	void CheckMine()
	{
		if ( _detonateAt is { } delay )
		{
			if ( delay > 0 ) return;
			if ( _disarmed ) GameObject.Destroy();
			else Detonate();
			return;
		}
		if ( _nextCheck > 0 ) return;
		_nextCheck = 0.1f;
		if ( _support is null )
		{
			var direction = WorldRotation.Forward;
			var back = Scene.Trace.Ray( WorldPosition + direction * 8, WorldPosition - direction * 32 )
				.IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( back.StartedSolid ) { _arm += 0.1f; return; }
			if ( !back.Hit ) { GameObject.Destroy(); return; }
			SetSupport( back.GameObject );
		}
		if ( !_support.IsValid() || _support.WorldTransform != _supportPose )
		{
			if ( Armed ) TriggerMine();
			else
			{
				var prefab = GameObject.GetPrefab( "mount://hl1/entities/items/weapon_tripmine.prefab" );
				if ( prefab.IsValid() )
					prefab.Clone( new Transform( WorldPosition + WorldRotation.Forward * 24, WorldRotation ) ).NetworkSpawn( true, null );
				GameObject.Destroy();
			}
			return;
		}
		if ( _arm > 0 ) return;
		var start = WorldPosition;
		var hit = Scene.Trace.Ray( start, start + WorldRotation.Forward * 2048 ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( Armed )
		{
			if ( System.MathF.Abs( BeamFraction - hit.Fraction ) > 0.001f ) TriggerMine();
			return;
		}

		BeamFraction = hit.Fraction;
		PlayMineSound( true );
	}

	protected override void OnUpdate()
	{
		if ( !IsMine || !Armed || _beam.IsValid() || Application.IsDedicatedServer ) return;
		var visual = new GameObject( GameObject, false, "Tripmine beam" ) { NetworkMode = NetworkMode.Never };
		_beam = visual.AddComponent<LineRenderer>();
		_beam.UseVectorPoints = true;
		_beam.VectorPoints = [WorldPosition, WorldPosition + WorldRotation.Forward * (2048 * BeamFraction)];
		_beam.Width = 1;
		_beam.Color = new Color( 0, 214f / 255, 198f / 255, 64f / 255 );
		if ( Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount )
			_beam.Texturing = TrailTextureConfig.Default with { Material = mount.GetTrailMaterial( "laserbeam" ), Scroll = 255f / 128 };
		_beam.Additive = true;
		_beam.Opaque = _beam.CastShadows = false;
		visual.Enabled = true;
	}
}
