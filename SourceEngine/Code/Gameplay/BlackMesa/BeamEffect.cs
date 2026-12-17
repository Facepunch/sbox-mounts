namespace Source1.BlackMesa;

/// <summary>Short-lived beams and impact particles drawn from Black Mesa's own materials and particle systems.</summary>
static class BeamEffect
{
	internal static void Draw( Vector3 start, Vector3 end, Color color, float width, float life, string mount, string material = "sprites/laserbeam" )
	{
		if ( Application.IsDedicatedServer ) return;
		var go = new GameObject( true, "Black Mesa beam" ) { NetworkMode = NetworkMode.Never };
		var temporary = go.AddComponent<TemporaryEffect>();
		temporary.DestroyAfterSeconds = life;
		if ( MountedEffects.AddBeam( go, material, mount ) is { IsValid: true } line )
			MountedEffects.SetBeam( line, start, end, width, 255, color );
	}

	/// <summary>The muzzle of a weapon's model, placed where the viewmodel is actually drawn.</summary>
	internal static GameObject Muzzle( BaseWeaponModel model, string viewAttachment )
	{
		if ( !model.IsValid() || !model.Renderer.IsValid() ) return null;
		var view = model as ViewModel;
		var attachment = model.Renderer.GetAttachmentObject( view.IsValid() ? viewAttachment : "muzzle" );
		return attachment.IsValid() && view.IsValid() ? view.EffectAnchor( attachment ) : attachment;
	}

	/// <summary>Switches off a particle system's refraction ("warp") layers, which are drawn as their raw distortion image here.</summary>
	internal static GameObject WithoutWarp( GameObject effect )
	{
		if ( !effect.IsValid() ) return effect;
		foreach ( var layer in effect.GetAllObjects( true ).Where( x => x.Name.Contains( "warp", System.StringComparison.OrdinalIgnoreCase ) ).ToArray() )
			layer.Enabled = false;
		return effect;
	}

	internal static void Particle( string name, Vector3 position, Vector3 normal, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( name, new Transform( position, Rotation.LookAt( normal ) ), mount );
	}

	internal static void PlaySound( string name, Vector3 position, string mount )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, mount ) is { } sound ) Sound.Play( sound, position );
	}

	/// <summary>Damage to whatever a trace hit, as a weapon's bullet would deal it.</summary>
	internal static bool Hurt( SceneTraceResult hit, float damage, Vector3 direction, GameObject attacker, GameObject weapon, float impulse = 0 )
	{
		if ( !hit.GameObject.IsValid() || hit.GameObject.GetComponentInParent<Component.IDamageable>() is not { } target ) return false;
		target.OnDamage( new DamageInfo( damage, attacker, weapon ) { Origin = hit.StartPosition, Position = hit.HitPosition, Impulse = direction * impulse } );
		return true;
	}
}
