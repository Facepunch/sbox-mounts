using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class DynamiteCharge : TimedGrenade
{
	internal const string FuseSample = "weapons/tntloop.wav";
	internal const string ModelPath = "mount://bhl/bhl_v3/models/w_dynamite.mdl.vmdl";
	[Property] public bool IsAerosol { get; set; }
	SoundHandle _fuseSound;
	ParticleEffect _sparks;
	TimeUntil _nextSpark;

	internal override float GravityScale => 1;
	internal override float Friction => 1;

	internal static void Throw( GameObject owner, Vector3 origin, Vector3 velocity, float fuse, GameMount mount, bool aerosol = false )
	{
		var charge = Spawn<DynamiteCharge>( owner, origin, velocity, fuse, aerosol ? "Incendiary aerosol" : "Dynamite charge", ModelPath,
			configure: item => item.IsAerosol = aerosol, effectsMount: mount );
		if ( fuse >= 0.1f )
			charge.GetComponent<Rigidbody>().AngularVelocity = Vector3.Up * Game.Random.Float( 500, 800 ).DegreeToRadian();
	}

	protected override void OnStart()
	{
		if ( IsAerosol ) GetComponent<ModelRenderer>()?.SetBodyGroup( "dynamite", 1 );
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "bhl" ) is not GameMount mount ) return;
		if ( !IsAerosol ) _fuseSound = NpcAudio.Play( mount.NpcAudio.Find( FuseSample ), WorldPosition, 0.25f, Game.Random.Float( 1, 1.2f ) );
		var effects = new GameObject( GameObject, true, "Dynamite fuse sparks" ) { NetworkMode = NetworkMode.Never };
		_sparks = StudioSparks.CreateEmitter( effects, mount );
	}

	protected override void OnUpdate()
	{
		if ( _fuseSound.IsValid() ) _fuseSound.Position = WorldPosition;
		if ( !_sparks.IsValid() || _nextSpark > 0 ) return;
		_nextSpark = 0.05f;
		var fuse = WorldTransform.PointToWorld( new Vector3( -4, -19, 1.5f ) );
		StudioSparks.Emit( _sparks, fuse, 2 );
	}

	protected override void OnDisabled() => _fuseSound?.Stop();

	internal override void OnBounce( Rigidbody body ) =>
		EffectsMount?.NpcAudio.Emit( "weapons/g_bounce", WorldPosition, volume: 0.25f );
}
