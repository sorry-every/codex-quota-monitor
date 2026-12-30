package main

import "strings"

func (s *server) list(roots projectRoots) ([]thread, error) {
	var sections struct{ Data []struct{ ID, Name string } }
	var result []thread
	seen := map[string]bool{}
	add := func(rows []thread, label string) {
		for _, r := range rows {
			if seen[r.ID] {
				continue
			}
			seen[r.ID] = true
			r.Group = label
			result = append(result, r)
		}
	}
	if s.call("threadSection/list", obj{"limit": 100}, &sections) == nil {
		for _, pin := range []bool{true, false} {
			for _, sec := range sections.Data {
				if strings.EqualFold(sec.Name, "Pinned") != pin {
					continue
				}
				rows, err := s.listRows(roots, obj{"sortKey": "section_position", "sortDirection": "asc", "sectionId": sec.ID})
				if err != nil {
					continue
				}
				label := sec.Name
				if pin {
					label = "置顶"
				}
				add(rows, label)
			}
		}
	}
	rows, err := s.listRows(roots, obj{"sortKey": "recency_at"})
	if err != nil {
		rows, err = s.listRows(roots, obj{"sortKey": "updated_at"})
	}
	if err != nil {
		return nil, err
	}
	for _, r := range rows {
		if r.ProjectID != "" {
			add([]thread{r}, "项目")
		}
	}
	add(rows, "最近")
	return result, nil
}
