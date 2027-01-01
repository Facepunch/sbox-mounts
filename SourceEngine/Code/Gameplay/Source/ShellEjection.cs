namespace Source1;

/// <param name="Lifetime">Seconds before the casing starts to fade, or null for a random second or two.</param>
internal record ShellEjection( string Model, string Attachment, float? Lifetime = null )
{
	public virtual void Eject( GameObject port, Rotation eye, Vector3 inherited, string mount, ViewModel view = null )
	{
		var forward = port.WorldRotation.Forward;
		WeaponEffects.EjectBrass( Model, view?.DrawnPosition( port ) ?? port.WorldPosition, view?.DrawnDirection( forward ) ?? forward, eye, mount, Lifetime );
	}

	public virtual void EjectFromMuzzle( GameObject muzzle, Rotation eye, Vector3 inherited, string mount ) { }
}
