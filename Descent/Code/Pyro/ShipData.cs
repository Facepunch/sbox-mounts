namespace Descent;

internal sealed partial class PigFile
{
	// BM.C bm_read_all, PLAYER.H: two ints, seven fix fields and eight local gun points.
	internal sealed record ShipData( int Model, int Explosion, float Mass, float Drag,
		float Thrust, float Wiggle, float RotThrust, Vector3[] Guns );
	internal ShipData Ship { get; private set; }
	int _powerups, _weapons;
	internal int PickupLight( int id ) => (uint)id < MaxPowerupTypes && id < I32( _powerups )
		? I32( _powerups + 4 + PowerupInfoSize * id + 12 ) : 0;
	internal (int Clip, int Sound, float Size) Pickup( int id )
	{
		if ( (uint)id >= MaxPowerupTypes || id >= I32( _powerups ) ) return (-1, -1, 0);
		int at = _powerups + 4 + PowerupInfoSize * id;
		return (I32( at ), I32( at + 4 ), Fix( I32( at + 8 ) ));
	}
	internal (float Energy, float Wait, int Ammo) Cost( int id )
	{
		int at = _weapons + 4 + WeaponInfoSize * id;
		return (Fix( I32( at + 23 ) ), Fix( I32( at + 27 ) ), _file[at + 14]);
	}
	void ReadShip( int p )
	{
		if ( p > _pigDataStart - 132 || (uint)I32( p ) >= Models.Count || Weapons.Length <= 20 ) return;
		float F( int o ) => Fix( I32( p + o ) );
		if ( F( 8 ) <= 0 || F( 12 ) <= 0 || F( 16 ) <= 0 || F( 32 ) <= 0 ) return;
		var guns = new Vector3[8];
		for ( int i = 0, o = 36; i < guns.Length; i++, o += 12 )
			guns[i] = PolyModelLoader.ToSbox( new Vector3( F( o ), F( o + 4 ), F( o + 8 ) ) ) * PolyModelLoader.UnitScale;
		Ship = new( I32( p ), I32( p + 4 ), F( 8 ), F( 12 ), F( 16 ), F( 28 ), F( 32 ), guns );
	}
}

public partial class GameMount
{
	void RegisterPyro( MountContext context )
	{
		if ( Pig.Ship is null ) return;
		static void Add( MountContext context, int id, string name )
		{
			var loader = new PyroLoader( id, name );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"items/{name.ToLowerInvariant().Replace( ' ', '_' )}.prefab", loader );
		}
		Add( context, -1, "Pyro-GX" );
		foreach ( var (id, name) in PyroPickup.Types )
		{
			var data = Pig.Pickup( id );
			if ( data.Size > 0 && Pig.ClipFrame( data.Clip, 0 ).Count > 0 ) Add( context, id, name );
		}
	}
}
