// Something to use when the player stands next to it: a person, a door, the lamp. The scripts for those are made from this one, so the
// player's script and the hint on the screen treat them all alike.
public abstract partial class Near : Behaviour
{
    [DataTip("Shown at the bottom of the screen. {Use} is the key for it.")]
    public string Hint = "{Use} Look";
    [DataTip("How close the player has to be.")]
    public float Reach = 1.6f;

    public virtual bool Usable => true;
    public abstract void Use(Hero hero);

    public float DistanceTo(SceneObject other) => Vector3.Distance(Object.WorldPosition, other.WorldPosition);
}
