namespace Quake.Mods.Rogue;

[Hide]
public sealed class AntiGravBelt : Powerup
{
	internal static readonly ArtifactItem Item = new( Artifact.AntiGravBelt, player => player.GetOrAddComponent<AntiGravBelt>(), "Anti-Grav Belt", "progs/beltup.mdl",
		"items/anti_grav_belt.prefab", "belt/pickup", "belt/fadeout", "belt/use" );
	protected override float Duration => 45;

	private Rigidbody body;
	private float originalGravity;
	private TimeUntil nextPing;

	protected override void OnEnabled()
	{
		body = GetComponent<PlayerController>()?.Body;
		if ( !body.IsValid() ) return;
		originalGravity = body.GravityScale;
		body.GravityScale = originalGravity * 0.25f;
	}

	protected override void OnDisabled()
	{
		if ( body.IsValid() && body.GravityScale == originalGravity * 0.25f ) body.GravityScale = originalGravity;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || Expires <= 3 || nextPing > 0 || EffectSound is null ) return;
		nextPing = 3;
		MapAudio.Play( EffectSound, WorldPosition, 0.4f );
	}
}
