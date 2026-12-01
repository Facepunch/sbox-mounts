using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Crazy Woman" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_crazybitch", "crazywoman", MonsterClass.AlienMonster, 37, 4, 72, 15.7f,
	Mount = "cof", Attack = NpcAttack.Melee, Damage = 4, Range = 64, Blood = Npc.BloodColor.Red )]
public sealed class CrazyWoman : RushingMeleeNpc
{
	const string RevealSequence = "babyappear";

	[Sync( SyncFlags.FromHost ), Change( nameof( RevealChanged ) )] bool BabyRevealed { get; set; }

	internal override string ChaseSequence => "walk";
	internal override string SwingSounds => "crazylady/knife_swing.wav";
	internal override string HitSounds => "crazylady/knife_hitbody";
	internal override string StrikeVoice => "crazylady/lady_attack";
	internal override float VoicePitch => Game.Random.Int( 95, 104 ) / 100f;
	internal override NpcSounds Sounds { get; } = new( Alert: "crazylady/lady_alert", Pain: "crazylady/lady_pain" );
	internal override int EffectiveBody => BabyRevealed ? 1 : base.EffectiveBody;
	internal override IEnumerable<StudioSequence> ExtraSequences => [..base.ExtraSequences, Find( RevealSequence ), Find( "point" )];

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = 28;

	internal override StudioSequence SelectMeleeSequence( GameObject target ) =>
		EffectiveBody == 0 && Find( RevealSequence ) is { } reveal ? reveal : base.SelectMeleeSequence( target );

	internal override void BeginAttack( GameObject target )
	{
		base.BeginAttack( target );
		if ( Action != RevealSequence || BabyRevealed ) return;

		Body = 1;
		BabyRevealed = true;
		var position = Renderer.GetAttachment( "attachment1" )?.Position ?? EyePosition;
		EmitSound( "crazylady/baby_burst.wav", WorldPosition, attenuation: 0.8f );
		BloodEffects.Spray( Definition.Blood, position, 16, Definition.Mount );
	}

	internal override void PainSound()
	{
		if ( Game.Random.Int( 0, 5 ) < 2 ) EmitSound( Sounds.Pain, WorldPosition, pitch: VoicePitch, speaker: this );
	}

	void RevealChanged( bool previous, bool current )
	{
		if ( Renderer.IsValid() && Renderer.Model.IsValid() ) ApplyAppearance( Renderer.Model );
	}
}
