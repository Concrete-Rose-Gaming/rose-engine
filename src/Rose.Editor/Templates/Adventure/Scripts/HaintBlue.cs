// Ground that spirits do not cross. In the Lowcountry and along the Gulf, porches are painted a pale blue to keep them out.
public partial class HaintBlue : Behaviour
{
    [DataTip("How far around it is safe.")]
    public float Radius = 2.5f;

    public bool Covers(Vector3 place) => Vector3.Distance(place, Object.WorldPosition) < Radius;
}
