namespace Diesel;

static class DieselSurfaces
{
	public static Surface Get( string name )
	{
		// Load base surfaces first so inherited responses resolve in fresh game contexts.
		var fallback = Surface.FindByName( "default" ) ?? Load( "default" )
			?? throw new InvalidOperationException( "Core default surface is unavailable." );
		return Surface.FindByName( name ) ?? Load( name ) ?? fallback;
	}

	// LoadAsync resolves core disk resources synchronously, including uncached, uncompiled files.
	static Surface Load( string name ) => ResourceLibrary.LoadAsync<Surface>( $"surfaces/{name}.surface" ).GetAwaiter().GetResult();
}
