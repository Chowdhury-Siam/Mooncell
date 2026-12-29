namespace NativeBrowser;

internal static class ProfileDragOrder
{
    internal static int Slot(double top,double step,int count) =>
        count<=1||step<=0?0:Math.Clamp((int)Math.Floor(top/step+.5),0,count-1);

    internal static bool Move(List<long> order,long id,int target){
        int from=order.IndexOf(id);
        if(from<0||target<0||target>=order.Count||from==target)return false;
        order.RemoveAt(from);order.Insert(target,id);return true;
    }
}
