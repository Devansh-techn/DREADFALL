using UnityEngine;

/// <summary>
/// Marker placed on the single parent object that owns every generated world object
/// (floors, walls, props, enemies, chests, portals, player, light). Tearing a world down
/// means destroying this one root, so nothing can leak or duplicate between builds.
/// The scene camera, HUD and game manager are deliberately NOT parented to it.
/// </summary>
public class RogueliteWorldRoot : MonoBehaviour
{
}
