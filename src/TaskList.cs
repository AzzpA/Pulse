using System;
using System.Globalization;
using System.Collections.Generic;

namespace LightTask
{
    internal enum Column { Name, Pid, Kind, Cpu, Memory, Read, Write, Threads }
    internal enum Filter { All, Apps, Background, Hung }

    internal static class Format
    {
        public static string N(double n, string spec) { return n.ToString(spec, CultureInfo.InvariantCulture); }
        public static string Percent(double n)
        {
            if (n < 0) return "—";
            return (n > 0 && n < 0.05) ? "<0.1%" : N(n, "F1") + "%";
        }
        public static string Ram(long n) { return N(n / 1048576d, "N1") + " MB"; }
        public static string Rate(double n)
        {
            if (n < 0) return "—";
            if (n < 1024) return N(n,"F0") + " B/s";
            if (n < 1048576) return N(n / 1024, "F1") + " KB/s";
            if (n < 1073741824) return N(n / 1048576, "F1") + " MB/s";
            return N(n / 1073741824, "F1") + " GB/s";
        }
        public static string Kind(TaskRow r) { return r.Hung ? "无响应" : r.HasWindow ? "应用" : "后台"; }
        public static string StartTime(TaskRow r)
        {
            try { return r.Start == 0 ? "—" : DateTime.FromFileTime(r.Start).ToString("yyyy-MM-dd HH:mm:ss"); }
            catch (ArgumentOutOfRangeException) { return "—"; }
        }
        public static string Info(TaskRow r)
        {
            return r.Name + (r.IsGroup ? "\t"+r.Members.Count+" 个同名进程" : "\tPID "+r.Pid+"\t"+Kind(r)) + "\tCPU " + Percent(r.Cpu)
                + "\t内存 " + Ram(r.Working) + "\t读取 " + Rate(r.Read) + "\t写入 " + Rate(r.Write)
                + "\t" + r.Threads + " 个线程\t" + r.Title;
        }
    }

    internal sealed class TaskList
    {
        public List<TaskRow> Items = new List<TaskRow>();
        public Filter Tab;
        public Column Sort = Column.Memory;
        public bool Descending = true;
        public string Query = "";
        public double TopCpu, TopMemory;
        public bool Grouped;
        public int Matches;
        public readonly HashSet<string> Expanded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public TaskRow Selected;
        public int SelectionIndex = -1;

        private int Compare(TaskRow a, TaskRow b)
        {
            int c;
            switch (Sort)
            {
                case Column.Name: c = string.Compare(a.Name,b.Name,StringComparison.OrdinalIgnoreCase); break;
                case Column.Pid: c = a.Pid.CompareTo(b.Pid); break;
                case Column.Kind:
                    c = (a.Hung ? 2 : a.HasWindow ? 1 : 0).CompareTo(b.Hung ? 2 : b.HasWindow ? 1 : 0);
                    break;
                case Column.Cpu: case Column.Read: case Column.Write:
                    double x=Sort==Column.Cpu ? a.Cpu : Sort==Column.Read ? a.Read : a.Write;
                    double y=Sort==Column.Cpu ? b.Cpu : Sort==Column.Read ? b.Read : b.Write;
                    // A process with no interval yet is unknown, even in ascending order.
                    if ((x<0)!=(y<0)) return x<0 ? 1 : -1;
                    c=x.CompareTo(y);
                    break;
                case Column.Threads: c = a.Threads.CompareTo(b.Threads); break;
                default: c = a.Working.CompareTo(b.Working); break;
            }
            if (c != 0) return Descending ? -c : c;
            if (Sort != Column.Name && Sort != Column.Pid)
            {
                c = b.Working.CompareTo(a.Working);
                if (c != 0) return c;
            }
            return a.Pid.CompareTo(b.Pid);
        }

        public void ChangeSort(Column col)
        {
            Descending = col == Sort ? !Descending : col != Column.Name && col != Column.Pid;
            Sort = col;
        }

        public void Select(int index)
        {
            SelectionIndex = index >= 0 && index < Items.Count ? index : -1;
            Selected = SelectionIndex < 0 ? null : Items[SelectionIndex];
        }

        private static double SumRate(double sum,double value)
        {
            if (value<0) return sum;
            return sum<0 ? value : sum+value;
        }
        private static void Include(TaskRow summary,TaskRow row)
        {
            summary.Members.Add(row);
            summary.Cpu=SumRate(summary.Cpu,row.Cpu);
            summary.Read=SumRate(summary.Read,row.Read);
            summary.Write=SumRate(summary.Write,row.Write);
            summary.Working+=row.Working;
            summary.Private+=row.Private;
            summary.Threads+=row.Threads;
            summary.Handles+=row.Handles;
            summary.Hung|=row.Hung;
            if (row.HasWindow && !summary.HasWindow) summary.Window=row.Window;
        }
        private List<TaskRow> Collapse(List<TaskRow> rows)
        {
            var groups=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var result=new List<TaskRow>(rows.Count);
            foreach (var row in rows)
            {
                int index;
                if (!groups.TryGetValue(row.Name,out index))
                {
                    groups[row.Name]=result.Count;
                    result.Add(row);
                    continue;
                }
                TaskRow total=result[index];
                if (!total.IsGroup)
                {
                    TaskRow first=total;
                    total=new TaskRow {Name=first.Name,Pid=first.Pid,Members=new List<TaskRow>()};
                    Include(total,first);
                    result[index]=total;
                }
                Include(total,row);
            }
            if (Expanded.Count>0) Expanded.RemoveWhere(delegate(string name) {
                int index;
                return !groups.TryGetValue(name,out index) || !result[index].IsGroup;
            });
            return result;
        }
        public bool ToggleSelected()
        {
            if (!Grouped || Selected==null || !Selected.IsGroup) return false;
            if (Expanded.Remove(Selected.Name))
                Items.RemoveRange(SelectionIndex+1,Selected.Members.Count);
            else
            {
                Expanded.Add(Selected.Name);
                Selected.Members.Sort(Compare);
                Items.InsertRange(SelectionIndex+1,Selected.Members);
            }
            return true;
        }
        private static int Identity(TaskRow row) {return row.IsGroup ? ~row.Pid : row.Pid;}
        private List<TaskRow> Expand(List<TaskRow> list,bool keepOrder)
        {
            if (!Grouped || Expanded.Count==0) return list;
            var result=new List<TaskRow>(Matches+Expanded.Count);
            foreach (var r in list)
            {
                result.Add(r);
                if (r.IsGroup && Expanded.Contains(r.Name))
                {
                    SortRows(r.Members,keepOrder);
                    result.AddRange(r.Members);
                }
            }
            return result;
        }
        private void SortRows(List<TaskRow> list,bool keepOrder)
        {
            if (!keepOrder || Items.Count==0) {list.Sort(Compare);return;}
            var ranks = new Dictionary<int,int>(Items.Count);
            for(int i=0;i<Items.Count;i++) ranks[Identity(Items[i])]=i;
            list.Sort(delegate(TaskRow a,TaskRow b) {
                int ai,bi;
                if(!ranks.TryGetValue(Identity(a),out ai)) ai=int.MaxValue;
                if(!ranks.TryGetValue(Identity(b),out bi)) bi=int.MaxValue;
                return ai==bi ? Compare(a,b) : ai.CompareTo(bi);
            });
        }
        public void Refresh(Sample sample, bool keepOrder)
        {
            Matches=0;
            TopMemory = 1;
            TopCpu = 0.5;
            var list = new List<TaskRow>(sample == null ? 0 : sample.Rows.Count);
            if (sample != null)
            {
                string q = Query.Trim();
                foreach (var r in sample.Rows.Values)
                {
                    if (Tab == Filter.Apps && !r.HasWindow || Tab == Filter.Background && r.HasWindow || Tab == Filter.Hung && !r.Hung) continue;
                    if (q.Length > 0 && r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                        r.Title.IndexOf(q,StringComparison.OrdinalIgnoreCase) < 0 && !r.Pid.ToString().Contains(q)) continue;
                    list.Add(r);
                }
                Matches=list.Count;
                if (Grouped) list=Collapse(list);
                foreach (var row in list)
                {
                    TopCpu=Math.Max(TopCpu,row.Cpu);
                    TopMemory=Math.Max(TopMemory,row.Working);
                }
                SortRows(list,keepOrder);
                list=Expand(list,keepOrder);
            }
            Items = list;
            Select(Selected == null ? -1 : Items.FindIndex(Selected.SameAs));
        }
    }
}
