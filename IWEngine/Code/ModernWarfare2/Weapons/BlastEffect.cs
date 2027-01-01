namespace IWEngine.ModernWarfare2;

/// <summary>s&amp;box's explosion without its damage and sound, for when the game's own isn't there.</summary>
static class BlastEffect
{
	const string ExplosionPrefab = "prefabs/engine/explosion_med.prefab";

	public static void Show( Vector3 position, Vector3 normal )
	{
		if ( GameObject.GetPrefab( ExplosionPrefab ) is not { } prefab ) return;
		var effect = prefab.Clone( new CloneConfig { Transform = new Transform( position, Rotation.LookAt( normal ) ), StartEnabled = false } );
		effect.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		foreach ( var damage in effect.GetComponentsInChildren<RadiusDamage>( true ).ToArray() ) damage.Destroy();
		foreach ( var sound in effect.GetComponentsInChildren<BaseSoundComponent>( true ).ToArray() ) sound.Destroy();
		effect.Enabled = true;
	}
}
