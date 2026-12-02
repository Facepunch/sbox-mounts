namespace GoldSrc.Nexon;

[Title( "Counter-Strike Nexon Hostage" )]
public sealed class Hostage : Follower
{
	internal override StudioSequence RestSequence => Leader.IsValid() ? Find( "idle_following_1" ) ?? base.RestSequence : base.RestSequence;
	internal override IEnumerable<StudioSequence> ExtraSequences => [Find( "idle_following_1" )];

	internal override void OnFollowStarted() => Speak( $"hostage/hos{Game.Random.Int( 1, 5 )}.wav" );
}
