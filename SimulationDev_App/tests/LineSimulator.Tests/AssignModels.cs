using LineSimulator.Model;

namespace LineSimulator.Tests;

internal static class AssignModels
{
    public static ModelDoc Build(bool twoStations)
    {
        var editor = new Editor();
        string? previous = null;
        string Add(string type,string name)
        {
            string id = editor.Add(type,150*editor.Doc.Elements.Count,60)!;
            editor.Rename(id,name);
            if (previous != null) editor.Connect(previous,0,id);
            previous = id;
            return id;
        }
        void Assign(string lines) => editor.SetValue(Add("assign","Assign "+(editor.Doc.Elements.Count(e=>e.Type=="assign")+1)), "lines",Value.Choice(lines));
        void Station(string name,int seconds) => editor.SetValue(Add("station",name),"cycle",new(seconds,"","s"));
        string declarations = "variable Count number = 0\nattribute Serial number\nattribute EnterTime number\nattribute TimeInLine number\n";
        Add("create","In");
        const string first = "Count = Count + 1\nSerial = Count\n";
        if (twoStations)
        {
            declarations += "attribute LeftS1 number\nattribute StartS2 number\nattribute Blocked number\nattribute BufferWait number";
            Assign(first+"EnterTime = TimeNow");
            Station("S1",30);
            Assign("LeftS1 = TimeNow");
            editor.SetValue(Add("buffer","Rack"),"holds",new(1));
            Assign("StartS2 = TimeNow");
            Station("S2",50);
            Assign("Blocked = LeftS1 - EnterTime - 30\nBufferWait = StartS2 - LeftS1\nTimeInLine = TimeNow - EnterTime");
        }
        else
        {
            declarations += "variable TotalWeight number = 0\nvariable LastType text = \"\"\nattribute PartType text\nattribute NewType number\nattribute Weight number";
            Assign(first+"PartType = IF(MOD(Serial,3)=0,\"B\",\"A\")\nNewType = IF(PartType=LastType,0,1)\nLastType = PartType\nWeight = IF(PartType=\"A\",2.5,4)\nEnterTime = TimeNow");
            Station("S1",60);
            Assign("TotalWeight = TotalWeight + Weight\nTimeInLine = TimeNow - EnterTime");
        }
        Add("dispose","Out");
        editor.SetValue(Editor.SettingsId,"declarations",Value.Choice(declarations));
        return editor.Doc;
    }
    internal static readonly string[] A = ["60,1,A,1,2.5,60","120,2,A,0,5,60","180,3,B,1,9,60","240,4,A,1,11.5,60","300,5,A,0,14,60","360,6,B,1,18,60"];
    internal static readonly string[] B = ["80,1,3,0,0,0,80","130,2,4,30,0,20,100","180,3,5,60,0,40,120","230,4,6,90,10,50,140","280,5,7,130,20,50,150","330,6,8,180,20,50,150","380,7,9,230,20,50,150","430,8,10,280,20,50,150"];
}
