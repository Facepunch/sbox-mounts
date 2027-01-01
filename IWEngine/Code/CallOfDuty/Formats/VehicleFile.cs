namespace IWEngine.CallOfDuty.Formats;

/// <summary>What the game says about a vehicle. Only United Offensive has some that players can use.</summary>
public sealed class VehicleFile( string name, byte[] file ) : ValueFile( name, file, "VEHICLEFILE" )
{
	/// <summary>From miles per hour to inches per second.</summary>
	const float MilesPerHour = 17.6f;

	/// <summary>What there would be to say about a machine gun that stands somewhere by itself.</summary>
	public static VehicleFile Of( WeaponFile gun ) => new( gun.Name, System.Text.Encoding.Latin1.GetBytes( string.Join( '\\', "VEHICLEFILE", "hasGunner", "1",
		"turretGunnerHorizSpanLeft", gun["leftArc"], "turretGunnerHorizSpanRight", gun["rightArc"], "turretGunnerVertSpanUp", gun["topArc"], "turretGunnerVertSpanDown", gun["bottomArc"], "useHintString", gun["useHintString"] ) ) );

	/// <summary>It turns with its front wheels, so not on the spot.</summary>
	public bool Steers => Is( "steerWheels" );
	public bool IsFixed => TopSpeed <= 0;
	public float TopSpeed => Number( "maxSpeed" ) * MilesPerHour;
	public float Acceleration => Number( "accel" ) * MilesPerHour;
	/// <summary>In degrees per second, and how fast it gets there.</summary>
	public float TurnRate => Number( "rotRate" );
	public float TurnAcceleration => Number( "rotAccel" );
	/// <summary>The highest thing that it drives over.</summary>
	public float StepHeight => Number( "stepsize", 25 );
	public float Front => Number( "collisionFrontDist", 60 );
	public float Back => Number( "collisionBackDist", 46 );
	public float LeanForward => Number( "accelFwdRollDegrees" );
	public float LeanSide => Number( "accelSideRollDegrees" );
	/// <summary>How far the treads' picture moves along.</summary>
	public bool HasTreads => Is( "texureScroll" ) && !Steers;

	public string MainGun => this["turretWeapon"];
	public string SideGun => this["turretAltWeapon"];
	public string TopGun => this["turretGunnerWeapon"];
	public bool HasGunner => Is( "hasGunner" );
	public int Passengers => Count( "numPassengers" );
	public float TurretLeft => Number( "turretHorizSpanLeft" );
	public float TurretRight => Number( "turretHorizSpanRight" );
	public float TurretUp => Number( "turretVertSpanUp" );
	public float TurretDown => Number( "turretVertSpanDown" );
	public float TurretRate => Number( "turretRotRate", 30 );
	public float TopUp => Number( "turretGunnerVertSpanUp", 30 );
	public float TopDown => Number( "turretGunnerVertSpanDown", 30 );
	public float TopRate => Number( "turretGunnerRotRate", 360 );

	public bool FeelsBullets => Is( "bulletDamage" );
	/// <summary>How much of the damage counts, by where it comes from.</summary>
	/// <param name="side">Such as "Front", "Side", "Behind", "Under" or "Bullet".</param>
	public float ShareAt( string side ) => Number( $"dmgScale{side}", 100 ) / 100;

	public string Hint => this["useHintString"];
	public string Idle => this["lowIdleSnd"];
	public string Engine => this["lowEngineSnd"];
	public string FastEngine => this["highEngineSnd"];
	/// <summary>The turret of a tank, and the horn of everything else.</summary>
	public string TurretSound => this["turretSpinSnd"];
	public string TurretStop => this["turretStopSnd"];
	public string Impact => this["impactSnd"];
}
