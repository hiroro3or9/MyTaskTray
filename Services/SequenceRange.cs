namespace MyTaskTray.Services;

internal readonly record struct SequenceRange(int Start, int Step, int Count)
{
    public int Last => At(Count - 1);
    private int At(int index) => checked((int)(Start + (long)Step * index));

    public static SequenceRange Create(int start, int step, int end)
    {
        if (step == 0) step = 1;
        long distance = (long)end - start;
        if (distance != 0 && Math.Sign(distance) != Math.Sign(step))
            throw new FormatException(step > 0 ? "終了番号は開始番号以上にしてください。" : "終了番号は開始番号以下にしてください。");
        long count = distance / step + 1;
        if (count > WorkflowList.MaxCount) throw new FormatException("一度に出力できるのは 1,000 件までです。");
        return new(start, step, (int)count);
    }

    public WorkflowList Expand(Func<int, string> expand)
    {
        return new(Values(expand));
    }

    private IEnumerable<WorkflowValue> Values(Func<int, string> expand)
    {
        for (int i = 0; i < Count; i++)
        {
            string text = expand(At(i));
            if (text.Length == 0) throw new FormatException("展開結果が空の項目があります。");
            yield return new WorkflowValue(text);
        }
    }
}
