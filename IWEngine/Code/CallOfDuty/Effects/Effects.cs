namespace IWEngine.CallOfDuty;

/// <summary>Plays the effects of this game.</summary>
static class Effects
{
	static IWMount Mount => IWMount.Of( GameMount.Id );

	/// <summary>Play an effect in a place, pointing up unless told otherwise.</summary>
	public static LiveEffect Play( Scene scene, string name, Vector3 position, Vector3? forward = null ) => EffectSystem.Play( Mount, scene, name, position, forward );
	public static LiveEffect Play( Scene scene, string name, Transform place ) => EffectSystem.Play( Mount, scene, name, place );
	/// <summary>Play an effect that stays with something, until that has no place any more.</summary>
	public static LiveEffect PlayOn( Scene scene, string name, Func<Transform?> follow, float leastLife = 0 ) => EffectSystem.PlayOn( Mount, scene, name, follow, leastLife );
	/// <summary>Play something that belongs to the map, which has to leave room for the rest.</summary>
	/// <param name="repeat">Start it anew after so many seconds, if it can do that by itself.</param>
	public static LiveEffect PlayScenery( Scene scene, string name, Transform place, float repeat = 0 ) => EffectSystem.PlayScenery( Mount, scene, name, place, repeat );
	/// <summary>Show a bullet on its way.</summary>
	public static void Shoot( Scene scene, GunTracer look, Vector3 from, Vector3 to ) => EffectSystem.Shoot( Mount, scene, look, from, to );
	/// <summary>What the pictures of a flamethrower's fire are called, before their number.</summary>
	public const string Flames = "flamethrowerFire";
	/// <summary>Have a gust of fire come out of something.</summary>
	public static void Spray( Scene scene, Vector3 from, Vector3 to ) => EffectSystem.Spray( Mount, scene, Flames, from, to );
	public static bool Has( string name ) => Mount?.HasEffect( name ) == true;
}
