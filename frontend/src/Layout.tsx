import { Alert, AppShell, Badge, Burger, Group, Menu, NavLink, Text, UnstyledButton } from '@mantine/core'
import { useDisclosure } from '@mantine/hooks'
import {
  IconChevronDown,
  IconChartLine,
  IconDatabaseSearch,
  IconFileAnalytics,
  IconKey,
  IconListCheck,
  IconLogout,
  IconSettings,
  IconUsers,
} from '@tabler/icons-react'
import { Outlet, useLocation, useNavigate } from 'react-router-dom'
import ChangePasswordModal from './pages/ChangePasswordModal'
import { useSession } from './session'

const links = [
  { to: '/dashboard', label: 'Dashboard', icon: IconChartLine, admin: false },
  { to: '/reports', label: 'Reports', icon: IconFileAnalytics, admin: false },
  { to: '/explorer', label: 'Data Explorer', icon: IconDatabaseSearch, admin: false },
  { to: '/users', label: 'Users', icon: IconUsers, admin: true },
  { to: '/audit', label: 'Audit trail', icon: IconListCheck, admin: true },
  { to: '/settings', label: 'Settings', icon: IconSettings, admin: true },
  { to: '/license', label: 'License', icon: IconKey, admin: false },
]

export default function Layout() {
  const { user, license, siteName, logout } = useSession()
  const [opened, { toggle, close }] = useDisclosure()
  const [pwdOpen, pwd] = useDisclosure()
  const navigate = useNavigate()
  const location = useLocation()

  return (
    <AppShell className="plant-shell" header={{ height: 52 }} navbar={{ width: 200, breakpoint: 'sm', collapsed: { mobile: !opened } }} padding="md">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between">
          <Group gap="sm">
            <Burger opened={opened} onClick={toggle} hiddenFrom="sm" size="sm" />
            <Text fw={700} size="lg" c="blue">
              PlantReport
            </Text>
            <Text c="dimmed" size="sm">
              {siteName && 'Site · ' + siteName}
            </Text>
          </Group>
          <Group gap="sm">
            {license && license.mode !== 'Licensed' && (
              <Badge color={license.readOnly ? 'red' : 'yellow'} variant="light">
                {license.readOnly ? 'Read-only' : `Trial: ${license.daysRemaining} days`}
              </Badge>
            )}
            <Menu position="bottom-end">
              <Menu.Target>
                <UnstyledButton data-testid="user-menu">
                  <Group gap={4}>
                    <Text size="sm">{user.userName}</Text>
                    <Badge size="xs" variant="outline">
                      {user.role}
                    </Badge>
                    <IconChevronDown size={14} />
                  </Group>
                </UnstyledButton>
              </Menu.Target>
              <Menu.Dropdown>
                <Menu.Item leftSection={<IconKey size={14} />} onClick={pwd.open}>
                  Change password
                </Menu.Item>
                <Menu.Item leftSection={<IconLogout size={14} />} onClick={logout}>
                  Sign out
                </Menu.Item>
              </Menu.Dropdown>
            </Menu>
          </Group>
        </Group>
      </AppShell.Header>
      <AppShell.Navbar p="xs">
        <Text size="xs" fw={600} c="dimmed" tt="uppercase" px="sm" py="xs">Operations</Text>
        {links
          .filter((l) => !l.admin || user.role === 'Admin')
          .map((l) => (
            <NavLink
              key={l.to}
              label={l.label}
              leftSection={<l.icon size={18} />}
              active={location.pathname.startsWith(l.to)}
              className="plant-nav"
              onClick={() => {
                navigate(l.to)
                close()
              }}
            />
          ))}
      </AppShell.Navbar>
      <AppShell.Main>
        {license?.readOnly && (
          <Alert color="red" mb="md" title="Read-only mode">
            {license.message} Viewing still works, but exports and changes are disabled until a valid license is installed.
          </Alert>
        )}
        <Outlet />
      </AppShell.Main>
      <ChangePasswordModal opened={pwdOpen} onClose={pwd.close} />
    </AppShell>
  )
}
