namespace Quake.Mods.Rogue;

[Hide]
public sealed class PowerShield : Powerup
{
	internal static readonly ArtifactItem Item = new( Artifact.PowerShield, player => player.GetOrAddComponent<PowerShield>(), "Power Shield", "progs/shield.mdl",
		"items/power_shield.prefab", "shield/pickup", "shield/fadeout", "shield/hit" );
	internal string ModelPath { get; set; }
	private TimeUntil nextFlash, nextSound;

	internal bool Protect( IDamageable.DamageEvent hit )
	{
		var source = hit.DamageInfo.Origin;
		if ( source == Vector3.Zero && hit.Instigator.IsValid() ) source = hit.Instigator.WorldPosition;
		var direction = (source - WorldPosition).WithZ( 0 );
		var player = GetComponent<PlayerController>();
		var facing = Rotation.FromYaw( player.IsValid() ? player.EyeAngles.yaw : WorldRotation.Yaw() );
		if ( Vector3.Dot( facing.Forward, direction ) < 0 ) return false;

		hit.AcceptedDamage *= hit.DamageInfo.Tags.Has( Nail.LavaDamageTag ) ? 0.7f : 0.3f;
		if ( nextFlash <= 0 && ModelPath is not null )
		{
			nextFlash = 0.3f;
			Flash( ModelPath, facing );
		}
		if ( nextSound <= 0 && EffectSound is not null )
		{
			nextSound = 0.5f;
			MapAudio.Play( EffectSound, WorldPosition );
		}
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Flash( string path, Rotation facing )
	{
		if ( Application.IsHeadless || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( GameObject, true, "Power shield" )
			{ NetworkMode = NetworkMode.Never, LocalPosition = Vector3.Up * 24, WorldRotation = facing };
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.1f;
	}
}
