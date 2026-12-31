namespace IWEngine.WorldAtWar;

/// <summary>s&amp;box's explosion without its damage and sound, or a small coloured flash.</summary>
[Hide]
public sealed class BlastEffect : Component
{
	const string ExplosionPrefab = "prefabs/engine/explosion_med.prefab";
	const float FlashTime = 0.25f, FlashRadius = 260;

	PointLight _light;
	Color _color;
	TimeSince _age;

	public static void Show( Scene scene, Vector3 position, Vector3 normal, Color? color )
	{
		if ( color is { } flash )
		{
			var spot = new GameObject( true, "Ray Gun Flash" ) { WorldPosition = position };
			spot.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			spot.AddComponent<BlastEffect>().Begin( flash );
			Spawn( "prefabs/effects/default_muzzleflash.prefab", new Transform( position, Rotation.LookAt( normal ), 3 ), flash );
			return;
		}
		Spawn( ExplosionPrefab, new Transform( position, Rotation.LookAt( normal ) ), null );
	}

	static void Spawn( string path, Transform transform, Color? tint )
	{
		if ( GameObject.GetPrefab( path ) is not { } prefab ) return;
		var effect = prefab.Clone( new CloneConfig { Transform = transform, StartEnabled = false } );
		effect.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		foreach ( var damage in effect.GetComponentsInChildren<RadiusDamage>( true ).ToArray() ) damage.Destroy();
		foreach ( var sound in effect.GetComponentsInChildren<BaseSoundComponent>( true ).ToArray() ) sound.Destroy();
		if ( tint is { } color )
			foreach ( var particles in effect.GetComponentsInChildren<ParticleEffect>( true ) ) particles.Tint = color;
		effect.Enabled = true;
	}

	void Begin( Color color )
	{
		_color = color;
		_age = 0;
		_light = AddComponent<PointLight>();
		_light.Radius = FlashRadius;
		_light.Shadows = false;
		_light.LightColor = color * 12 * MapColors.LightShare;
	}

	protected override void OnUpdate()
	{
		if ( _age > FlashTime ) GameObject.Destroy();
		else if ( _light.IsValid() ) _light.LightColor = _color * 12 * MapColors.LightShare * (1 - _age / FlashTime);
	}
}
