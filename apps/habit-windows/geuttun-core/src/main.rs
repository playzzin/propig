//! One bounded request per process. No networking, configuration, system access or shell.
use std::io::{self, Read};

const LIMIT: usize = 32768;

fn normalized(value: &str) -> String {
    value
        .trim_end_matches(['.', '?', '!'])
        .chars()
        .filter(|c| !c.is_whitespace())
        .flat_map(char::to_uppercase)
        .collect()
}

fn matches(kind: &str, name: &str, text: &str) -> bool {
    let label = normalized(name);
    if label.is_empty() {
        return false;
    }
    match kind {
        "page" => text == format!("그뚠뎃{label}페이지보여줘"),
        "group" | "workspace" => {
            let Some(suffix) = text.strip_prefix(&label) else {
                return false;
            };
            matches!(suffix, "" | "열어" | "열어줘" | "시작" | "실행")
                || (kind == "workspace"
                    && matches!(suffix, "환경열어" | "환경열어줘" | "작업환경열어"))
        }
        _ => false,
    }
}

fn parse(body: &str) -> Result<String, &'static str> {
    if body.len() > LIMIT || body.contains('\0') {
        return Err("invalid");
    }
    let mut rows = body.lines();
    let id = rows
        .next()
        .filter(|x| x.len() == 32 && x.bytes().all(|b| b.is_ascii_hexdigit()))
        .ok_or("id")?;
    let text = rows
        .next()
        .filter(|x| x.len() <= 512 && !x.chars().any(char::is_control))
        .ok_or("invalid")?;
    let query = normalized(text);
    let mut found = (query == "방금배치되돌려").then_some(("undo", 0usize));
    let mut ambiguous = false;
    for (i, row) in rows.enumerate() {
        let mut cells = row.split('\t');
        let kind = cells.next().ok_or("invalid")?;
        let index = cells
            .next()
            .and_then(|s| s.parse::<usize>().ok())
            .ok_or("invalid")?;
        let name = cells.next().ok_or("invalid")?;
        if i >= 128
            || index >= 128
            || !matches!(kind, "workspace" | "page" | "group")
            || cells.next().is_some()
            || name.is_empty()
            || name.len() > 512
            || name.chars().any(char::is_control)
        {
            return Err("invalid");
        }
        if matches(kind, name, &query) {
            if found.is_some_and(|x| x != (kind, index)) {
                ambiguous = true;
            }
            found = Some((kind, index));
        }
    }
    let (kind, index) = if ambiguous {
        ("ambiguous", 0)
    } else {
        found.unwrap_or(("unknown", 0))
    };
    Ok(format!("{id}\t{kind}\t{index}"))
}

fn main() {
    let mut buf = String::new();
    if io::stdin()
        .take((LIMIT + 1) as u64)
        .read_to_string(&mut buf)
        .is_err()
    {
        std::process::exit(2)
    }
    match parse(&buf) {
        Ok(result) => println!("{result}"),
        Err(_) => std::process::exit(2),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    fn test(phrase: &str, rows: &str) -> String {
        let id = "1234567890abcdef1234567890abcdef";
        parse(&format!("{id}\n{phrase}\n{rows}"))
            .unwrap()
            .strip_prefix(id)
            .unwrap()
            .to_owned()
    }
    #[test]
    fn workspace_and_alias() {
        let names = "workspace\t1\t청연 개발\nworkspace\t1\t코딩";
        assert_eq!(test("청연 개발 환경 열어", names), "\tworkspace\t1");
        assert_eq!(test("코딩 시작", names), "\tworkspace\t1");
    }
    #[test]
    fn pages_and_undo() {
        assert_eq!(
            test("그뚠뎃 개발 페이지 보여줘", "page\t2\t개발"),
            "\tpage\t2"
        );
        assert_eq!(test("방금 배치 되돌려", ""), "\tundo\t0");
    }
    #[test]
    fn ambiguous_is_not_actionable() {
        assert_eq!(
            test("청연 실행", "group\t0\t청연\ngroup\t1\t청 연"),
            "\tambiguous\t0"
        );
        assert_eq!(
            test("청연 실행", "group\t0\t청연\ngroup\t0\t청연"),
            "\tgroup\t0"
        );
    }
    #[test]
    fn malformed_and_unknown() {
        assert_eq!(test("미등록 열어", "group\t1\t메모"), "\tunknown\t0");
        assert_eq!(test("청연 열어 && 실행", "group\t0\t청연"), "\tunknown\t0");
        assert!(parse("bad\nbad").is_err());
        assert!(parse(&"a".repeat(LIMIT + 1)).is_err());
        assert!(parse("1234567890abcdef1234567890abcdef\n열어\ngroup\t0\tx\ty").is_err());
    }
}
