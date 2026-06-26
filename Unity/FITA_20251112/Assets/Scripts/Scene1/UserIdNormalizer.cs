using System.Text.RegularExpressions;

public static class UserIdNormalizer
{
    // 규칙:
    // 1) 숫자만 추출
    // 2) 최소 6자리 필요
    // 3) 뒤 6자리만 사용(정책 고정)
    // 4) 첫 자리가 0이면 9로 치환: 046118 -> 946118
    public static bool TryNormalizeToInt(string raw, out int id)
    {
        id = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var digits = Regex.Replace(raw.Trim(), @"\D", "");
        if (digits.Length < 6) return false;

        digits = digits.Substring(digits.Length - 6);

        if (digits[0] == '0')
            digits = '9' + digits.Substring(1);

        return int.TryParse(digits, out id);
    }
}
