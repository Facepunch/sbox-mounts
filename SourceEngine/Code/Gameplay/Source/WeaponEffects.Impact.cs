namespace Source1;

static partial class WeaponEffects
{
	internal static Transform DecalTransform( GameObject target, Vector3 position, Vector3 normal )
		=> target.WorldTransform.ToLocal( new Transform( position, Rotation.LookAt( -normal, Vector3.Random ) ) );

	internal static void PlaceDecal( GameObject prefab, GameObject target, Vector3 position, Vector3 normal )
	{
		if ( target.IsValid() ) PlaceDecal( prefab, target, DecalTransform( target, position, normal ) );
	}

	internal static void PlaceDecal( GameObject prefab, GameObject target, Transform local )
	{
		if ( !prefab.IsValid() || !target.IsValid() ) return;
		var mark = prefab.Clone( local, target );
		mark.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
	}
}
