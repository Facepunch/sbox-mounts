namespace IdTech3.jedi;

/// <summary>Force-free rules translated from codemp/game/ai_main.c.</summary>
public static class JediBotCombat
{
	// codemp/game/ai_main.c: BotGetWeaponRange/GetIdealDestination, ScanForEnemies, BotWeaponBlockable.
	public static float PreferredDistance( JediWeaponId weapon ) => weapon switch
	{
		JediWeaponId.Saber or JediWeaponId.StunBaton => 1,
		JediWeaponId.Bowcaster or JediWeaponId.Demp2 or JediWeaponId.Flechette or JediWeaponId.RocketLauncher or JediWeaponId.Thermal or JediWeaponId.TripMine or JediWeaponId.DetPack => 300,
		_ => 128
	};
	public static JediSaberStyle SaberStyle( float enemyHealth, int skill, bool strongPower ) => enemyHealth > 75 && skill >= 5 && strongPower ? JediSaberStyle.Strong
		: enemyHealth > 40 && skill >= 3 ? JediSaberStyle.Medium : JediSaberStyle.Fast;
	public static bool Blockable( JediWeaponId weapon ) => weapon is not (JediWeaponId.StunBaton or JediWeaponId.Disruptor or JediWeaponId.Demp2 or JediWeaponId.RocketLauncher or JediWeaponId.Thermal or JediWeaponId.TripMine or JediWeaponId.DetPack);
	public static bool InSightCone( Angles facing, Angles target ) => Math.Abs( (facing.yaw - target.yaw + 540) % 360 - 180 ) <= 45 && Math.Abs( (facing.pitch - target.pitch + 540) % 360 - 180 ) <= 45;
	public static float AimError( float accuracy, int skill, bool perfect, bool targetMoving, bool botMoving )
	{
		if ( perfect || !targetMoving )
			return 0;
		float value = accuracy / Math.Clamp( skill, 1, 5 ) * 1.25f;
		if ( botMoving )
			value *= 1.15f;
		return value < 1 ? 0 : Math.Min( value, 90 );
	}
	public static float LeadAmount( JediWeaponId weapon ) => weapon switch
	{
		JediWeaponId.BlasterPistol => .5f,
		JediWeaponId.Blaster => .35f,
		JediWeaponId.Bowcaster => .5f,
		JediWeaponId.Repeater => .45f,
		JediWeaponId.Demp2 => .35f,
		JediWeaponId.RocketLauncher => .7f,
		_ => 0
	};
	public static Vector3 LeadPoint( Vector3 point, Vector3 velocity, float distance, JediWeaponId weapon )
	{
		float speed = Math.Min( Math.Abs( velocity.x ) + Math.Abs( velocity.y ) + Math.Abs( velocity.z ), 400 );
		int units = (int)(distance * .9f * LeadAmount( weapon ) * (speed > 0 ? speed * .0012f : 1));
		return point + velocity.Normal * units;
	}
	public static bool Secondary( JediWeaponId weapon, float distance ) => weapon switch
	{
		JediWeaponId.BlasterPistol => distance < 300,
		JediWeaponId.Bowcaster => distance > 300,
		JediWeaponId.Repeater => distance > 250 && distance < 600,
		JediWeaponId.Blaster => distance < 300,
		_ => false // Rocket lock and charged alternate modes need their dedicated bot state.
	};
	public static float TurnAxis( float current, float goal, ref float velocity, float factor, float maxTurn, float dt )
	{
		float diff = (current - goal + 540) % 360 - 180;
		float maxChange = maxTurn * dt;
		velocity += velocity - diff * Math.Clamp( factor, .001f, 1 );
		if ( velocity > 180 )
			velocity = maxChange;
		if ( velocity < -180 )
			velocity = -maxChange;
		current += Math.Clamp( velocity, -maxChange, maxChange );
		velocity *= .45f * (1 - Math.Clamp( factor, .001f, 1 ));
		return (current + 540) % 360 - 180;
	}
	public static float CombatTurnFactor( float turnSpeed, int skill ) => turnSpeed * skill * (skill <= 1 ? .4f : skill <= 2 ? .6f : skill <= 3 ? .8f : 1);
	public static bool InFireCone( Angles facing, Angles target, JediWeaponId weapon, float distance, bool charging = false )
	{
		float fov = weapon == JediWeaponId.RocketLauncher ? 40 : 60;
		if ( charging )
			fov = 160;
		if ( distance < 128 )
			fov *= 2;
		return Math.Abs( (facing.yaw - target.yaw + 540) % 360 - 180 ) <= fov * .5f && Math.Abs( (facing.pitch - target.pitch + 540) % 360 - 180 ) <= fov * .5f;
	}
}
