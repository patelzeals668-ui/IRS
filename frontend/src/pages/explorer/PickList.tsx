import { Badge, Card, CloseButton, Group, ScrollArea, Skeleton, Stack, Text, TextInput, UnstyledButton } from '@mantine/core'
import { IconSearch } from '@tabler/icons-react'
import { useDeferredValue, useMemo, useState, type ReactNode } from 'react'

const MAX_RENDERED = 300

export interface PickItem {
  key: string
  label: string
  description?: ReactNode
  badge?: ReactNode
  disabled?: boolean
}

interface Props {
  title: string
  icon: ReactNode
  items: PickItem[] | undefined
  loading: boolean
  error?: string | null
  selected: string | null
  onSelect: (key: string) => void
  placeholder: string
  empty: string
  testId: string
}

export default function PickList({ title, icon, items, loading, error, selected, onSelect, placeholder, empty, testId }: Props) {
  const [search, setSearch] = useState('')
  const deferred = useDeferredValue(search)
  const filtered = useMemo(() => {
    const q = deferred.trim().toLowerCase()
    return (items ?? []).filter((i) => !q || i.label.toLowerCase().includes(q))
  }, [items, deferred])

  return (
    <Card withBorder padding="sm" h="100%" data-testid={testId}>
      <Stack gap="xs" h="100%">
        <Group justify="space-between" wrap="nowrap">
          <Group gap={6} wrap="nowrap">
            {icon}
            <Text fw={600}>{title}</Text>
          </Group>
          {items && (
            <Badge variant="light" color="gray">
              {items.length.toLocaleString()}
            </Badge>
          )}
        </Group>
        <TextInput
          size="xs"
          placeholder={placeholder}
          leftSection={<IconSearch size={14} />}
          value={search}
          onChange={(e) => setSearch(e.currentTarget.value)}
          rightSection={search ? <CloseButton size="xs" onClick={() => setSearch('')} aria-label="Clear search" /> : null}
          disabled={!items}
        />
        <ScrollArea h={380} type="auto" offsetScrollbars>
          {loading ? (
            <Stack gap={6} data-testid={`${testId}-loading`}>
              {Array.from({ length: 9 }, (_, i) => (
                <Skeleton key={i} h={34} radius="sm" />
              ))}
            </Stack>
          ) : error ? (
            <Text size="sm" c="red">
              {error}
            </Text>
          ) : !items ? (
            <Text size="sm" c="dimmed" ta="center" mt="xl">
              {empty}
            </Text>
          ) : filtered.length === 0 ? (
            <Text size="sm" c="dimmed" ta="center" mt="xl">
              Nothing matches "{deferred}".
            </Text>
          ) : (
            <Stack gap={2}>
              {filtered.slice(0, MAX_RENDERED).map((item) => (
                <UnstyledButton
                  key={item.key}
                  className="explorer-item"
                  data-active={item.key === selected || undefined}
                  data-disabled={item.disabled || undefined}
                  disabled={item.disabled}
                  onClick={() => onSelect(item.key)}
                  title={item.label}
                >
                  <Group justify="space-between" wrap="nowrap" gap="xs">
                    <div style={{ minWidth: 0 }}>
                      <Text size="sm" truncate>
                        {item.label}
                      </Text>
                      {item.description && (
                        <Text size="xs" c="dimmed" truncate>
                          {item.description}
                        </Text>
                      )}
                    </div>
                    {item.badge}
                  </Group>
                </UnstyledButton>
              ))}
              {filtered.length > MAX_RENDERED && (
                <Text size="xs" c="dimmed" ta="center" py="xs">
                  Showing {MAX_RENDERED} of {filtered.length.toLocaleString()}. Type to narrow the list.
                </Text>
              )}
            </Stack>
          )}
        </ScrollArea>
      </Stack>
    </Card>
  )
}
