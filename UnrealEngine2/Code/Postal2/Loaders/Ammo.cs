using Sandbox;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2;

internal sealed class Ammo( string title, int capacity, int multiplayerCapacity, Ammo.Hits hits = null ) : ResourceLoader<GameMount>
{
	internal sealed record Hits( string PropSparks, string Smoke, string Dirt, string WallSparks, string[] WallSounds, string[] Ricochets, string[] FleshSounds,
		BulletAmmo.Chances Chances, string Decal, float Lifetime, float Depth );

	protected override object Load()
	{
		WeaponAmmo ammo = hits is null ? new WeaponAmmo() : new BulletAmmo
		{
			PropSparks = Effect( hits.PropSparks ), Smoke = Effect( hits.Smoke ), Dirt = Effect( hits.Dirt ), WallSparks = Effect( hits.WallSparks ),
			Ricochets = Sounds( hits.Ricochets ), WallSounds = Sounds( hits.WallSounds ), FleshSounds = Sounds( hits.FleshSounds ), Probability = hits.Chances,
			BulletHole = GameResource.Load<DecalDefinition>( $"mount://{Host.Ident}/{hits.Decal}" ), DecalLife = hits.Lifetime, DecalDepth = hits.Depth
		};
		ammo.Title = title;
		ammo.MaxReserve = capacity;
		ammo.MultiplayerCapacity = multiplayerCapacity;
		return ammo;
	}

	GameObject Effect( string path ) => path is null ? null : GameObject.GetPrefab( $"mount://{Host.Ident}/{path}" );
	SoundFile[] Sounds( string[] paths ) => paths?.Select( path => SoundFile.Load( $"mount://{Host.Ident}/sounds/{path}.vsnd" ) ).ToArray();
}

internal sealed class BulletHole( string material, float scale ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var texture = Material.Load( $"mount://{Host.Ident}/{material}" ).GetTexture( "g_tColor" );
		return new DecalDefinition { ColorTexture = texture, Width = texture.Width * scale, Height = texture.Height * scale };
	}
}
