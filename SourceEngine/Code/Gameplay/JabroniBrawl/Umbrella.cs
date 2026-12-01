namespace Source1.JabroniBrawl;

public sealed class Umbrella : DelayedMeleeWeapon
{
	static readonly string[] HitClips = ["attack1", "attack2hit", "attack3hit"];
	static readonly string[] MissClips = ["attack1miss", "attack2", "attack3"];

	public Umbrella() : base( 30, 0.45f )
	{
		PunchPitch = new( 5, 8 );
		PunchYaw = new( -10, -8 );
		PunchResponse = PunchResponses.AddImpulse;
	}


	protected override string SwingClip( bool hit, bool alternate ) => (hit ? HitClips : MissClips)[Game.Random.Int( 0, 2 )];

	protected override void OnSwingStarted( SceneTraceResult hit, bool alternate )
	{
		if ( hit.GameObject?.GetComponentInParent<PlayerController>().IsValid() == true )
			KickView( new Angles( Game.Random.Float( 4, 9 ), Game.Random.Float( -8, 8 ), 0 ) );
		else KickView();
	}
}
