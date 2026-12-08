using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
namespace StudentProjects.Api.Services;
// Narrow OpenXML reader: first template sheet, text/numeric cells, no formula evaluation.
public static class StudentWorkbook
{
    public const string Mime="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public sealed record Row(int Number,string FullName,string Email,string StudentCode,string Faculty);
    private static readonly XNamespace S="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static List<Row> Read(Stream stream)
    {
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        if(zip.Entries.Count>100||zip.Entries.Sum(e=>e.Length)>4_000_000||zip.Entries.Any(e=>e.Length>2_000_000))throw new InvalidDataException();
        XDocument Xml(string name){var entry=zip.GetEntry(name)??throw new InvalidDataException();using var input=entry.Open();using var reader=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2_000_000});return XDocument.Load(reader);}
        // Template deliberately fixes sheet1; reject workbooks with an ambiguous first sheet mapping.
        XNamespace r="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel="http://schemas.openxmlformats.org/package/2006/relationships";
        var sheet=Xml("xl/workbook.xml").Descendants(S+"sheet").FirstOrDefault()??throw new InvalidDataException();
        var links=Xml("xl/_rels/workbook.xml.rels").Descendants(rel+"Relationship").Where(x=>(string?)x.Attribute("Id")== (string?)sheet.Attribute(r+"id")).ToArray();
        if(links.Length!=1)throw new InvalidDataException();
        var relation=links[0];
        if((string?)relation.Attribute("TargetMode")=="External")throw new InvalidDataException();
        var target=(string?)relation.Attribute("Target");if(target is not "worksheets/sheet1.xml" and not "/xl/worksheets/sheet1.xml")throw new InvalidDataException();
        var shared=zip.GetEntry("xl/sharedStrings.xml") is null?[]:Xml("xl/sharedStrings.xml").Descendants(S+"si").Select(i=>string.Concat(i.Descendants(S+"t").Select(t=>t.Value))).ToArray();
        var records=new List<(int Number,string[] Cells)>();
        foreach(var row in Xml("xl/worksheets/sheet1.xml").Descendants(S+"row")){
            if(records.Count>100)throw new InvalidDataException();var cells=new string[4];Array.Fill(cells,"");
            foreach(var cell in row.Elements(S+"c")){
                if(cell.Element(S+"f") is not null)throw new InvalidDataException();
                var address=(string?)cell.Attribute("r")??throw new InvalidDataException();var column=new string(address.TakeWhile(char.IsLetter).ToArray());
                if(column.Length!=1||column[0]<'A'||column[0]>'D'){if(!string.IsNullOrEmpty(cell.Value))throw new InvalidDataException();continue;}
                var kind=(string?)cell.Attribute("t");var value=cell.Element(S+"v")?.Value??"";
                if(kind=="s"){if(!int.TryParse(value,out var index)||index<0||index>=shared.Length)throw new InvalidDataException();value=shared[index];}
                else if(kind=="inlineStr")value=string.Concat(cell.Descendants(S+"t").Select(t=>t.Value));
                else if(kind is not null and not "n" and not "str")throw new InvalidDataException();
                if(value.Length>300)throw new InvalidDataException();cells[column[0]-'A']=value.Trim();
            }
            if(cells.All(string.IsNullOrWhiteSpace))continue;records.Add((int.TryParse((string?)row.Attribute("r"),out var number)?number:records.Count+1,cells));
        }
        if(records.Count<2||!records[0].Cells.SequenceEqual(new[]{"Họ tên","Email","Mã sinh viên","Khoa"}))throw new InvalidDataException();
        return records.Skip(1).Select(x=>new Row(x.Number,x.Cells[0],x.Cells[1],x.Cells[2],x.Cells[3])).ToList();
    }
    public static byte[] Template()
    {
        using var memory=new MemoryStream();using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true)){
            void Write(string name,string xml){using var output=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false));output.Write(xml);}
            Write("[Content_Types].xml","<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Write("_rels/.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Write("xl/workbook.xml","<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Sinh viên\" sheetId=\"1\" r:id=\"r1\"/></sheets></workbook>");
            Write("xl/_rels/workbook.xml.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            var headers=new[]{"Họ tên","Email","Mã sinh viên","Khoa"};var xml=new XElement(S+"worksheet",new XElement(S+"cols",new XElement(S+"col",new XAttribute("min",1),new XAttribute("max",4),new XAttribute("width",30),new XAttribute("customWidth",1))),new XElement(S+"sheetData",new XElement(S+"row",new XAttribute("r",1),headers.Select((h,i)=>new XElement(S+"c",new XAttribute("r",$"{(char)('A'+i)}1"),new XAttribute("t","inlineStr"),new XElement(S+"is",new XElement(S+"t",h)))))));
            Write("xl/worksheets/sheet1.xml",xml.ToString());
        }return memory.ToArray();
    }
}
