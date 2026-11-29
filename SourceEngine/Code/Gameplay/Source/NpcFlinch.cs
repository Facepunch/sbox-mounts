namespace Source1;

internal static class NpcFlinch
{
	// Only players and NPCs set the base light/heavy damage conditions in OnTakeDamage_Alive.
	internal static bool FromCharacter( GameObject attacker ) => Npcs.IsPlayer( attacker )
		|| attacker.IsValid() && attacker.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid();

	internal static bool IsHeavy( float damage ) => damage > 20;

	internal static (string Gesture, string FullBody) HitRegion( DamageInfo damage )
	{
		bool Hit( string tag ) => damage.Hitbox?.Tags.Contains( tag ) == true || damage.Tags.Contains( tag );
		if ( Hit( "head" ) || damage.Tags.Contains( DamageTags.Headshot ) ) return ("ACT_GESTURE_FLINCH_HEAD", "ACT_FLINCH_HEAD");
		if ( Hit( "chest" ) ) return ("ACT_GESTURE_FLINCH_CHEST", "ACT_FLINCH_CHEST");
		if ( Hit( "stomach" ) ) return ("ACT_GESTURE_FLINCH_STOMACH", "ACT_FLINCH_STOMACH");
		if ( Hit( "left_arm" ) ) return ("ACT_GESTURE_FLINCH_LEFTARM", "ACT_FLINCH_LEFTARM");
		if ( Hit( "right_arm" ) ) return ("ACT_GESTURE_FLINCH_RIGHTARM", "ACT_FLINCH_RIGHTARM");
		if ( Hit( "left_leg" ) ) return ("ACT_GESTURE_FLINCH_LEFTLEG", "ACT_FLINCH_LEFTLEG");
		if ( Hit( "right_leg" ) ) return ("ACT_GESTURE_FLINCH_RIGHTLEG", "ACT_FLINCH_RIGHTLEG");
		return default;
	}
}
