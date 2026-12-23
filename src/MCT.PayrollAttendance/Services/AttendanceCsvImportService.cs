using System.Text;

namespace MCT.PayrollAttendance.Services;

/// <summary>Splits CSV lines and gives the sample attendance file. Attendance is computed when a file is imported.</summary>
public static class AttendanceCsvImportService
{
    public static string GenerateSampleCsvTemplate()
    {
        var sb = new StringBuilder();
        sb.AppendLine("EmployeeId,Name,Company,Role,Date,AmIn,AmOut,PmIn,PmOut,Location,Status");
        sb.AppendLine("EMP-2026-001,Bernadette Balagot,MCT Hotel,Supervisor,2026-05-01,07:55 AM,12:00 PM,01:00 PM,06:30 PM,\"Withston Street, Warehouse\",");
        sb.AppendLine("EMP-2026-002,John Doe,MCT Hotel,Front Desk Lead,2026-05-01,08:18 AM,12:00 PM,01:00 PM,05:00 PM,\"Withston Street, Warehouse\",");
        sb.AppendLine("EMP-2026-003,Maria Santos,MCT Corp,HR Specialist,2026-05-01,07:50 AM,12:00 PM,01:00 PM,05:00 PM,\"HQ Building, Floor 3\",");
        sb.AppendLine("EMP-2026-004,Angelo Reyes,MCT Tech,IT Administrator,2026-05-01,08:12 AM,12:00 PM,01:00 PM,05:45 PM,\"Server Wing, HQ\",");
        sb.AppendLine("EMP-2026-005,Liza Cruz,MCT Corp,Payroll Officer,2026-05-01,,,,,\"Finance Office, HQ\",Absent");
        return sb.ToString();
    }

    public static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        result.Add(current.ToString());
        return result;
    }
}
